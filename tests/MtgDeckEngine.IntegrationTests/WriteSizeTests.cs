using System.Text;
using VDS.RDF;
using VDS.RDF.Writing.Formatting;
using Xunit;

namespace MtgDeckEngine.IntegrationTests;

/// <summary>
/// The write-size limit, and the proof that chunking around it is load-bearing.
///
/// Fuseki posts SPARQL Update as an HTTP form and Jetty rejects form bodies over
/// 20 MB. The rejection reaches the client as a bare HTTP 500 with nothing about
/// size in it, which is why the TopDeck ingest failed silently for as long as it
/// did: the batch was measured in tournaments, and a single large EDH event is
/// tens of thousands of triples.
///
/// Two tests, and the second is the one that matters. Asserting only that a
/// large write succeeds would still pass if <c>MaxBytesPerUpdate</c> were raised
/// past the limit, so the pair asserts both that the repository copes and that
/// the store really would have refused the un-chunked form.
/// </summary>
[Collection(FusekiCollection.Name)]
public sealed class WriteSizeTests(FusekiFixture fuseki)
{
    /// <summary>
    /// Comfortably past Jetty's 20 MB with one request to spare, so the test
    /// exercises several chunks rather than exactly two.
    /// </summary>
    private const int TripleCount = 180_000;

    private const string Predicate = "http://example.org/mtg#containsCard";

    private static IGraph BuildLargeGraph(string subject)
    {
        var g = new VDS.RDF.Graph();
        var s = g.CreateUriNode(new Uri(subject));
        var p = g.CreateUriNode(new Uri(Predicate));

        for (var i = 0; i < TripleCount; i++)
            g.Assert(s, p, g.CreateUriNode(new Uri(
                $"http://example.org/mtg#card/00000000-0000-0000-0000-{i:D12}")));

        return g;
    }

    private static long SerialisedBytes(IGraph g)
    {
        var fmt = new NTriplesFormatter();
        long bytes = 0;
        foreach (var t in g.Triples) bytes += Encoding.UTF8.GetByteCount(fmt.Format(t)) + 1;
        return bytes;
    }

    [SkippableFact]
    public async Task A_graph_past_the_form_limit_is_written_whole()
    {
        Skip.If(fuseki.SkipReason is not null, fuseki.SkipReason);
        var subject = fuseki.NewSubject();

        var g = BuildLargeGraph(subject);
        var bytes = SerialisedBytes(g);

        // The test is only meaningful if the payload really exceeds the limit,
        // so that is measured rather than assumed.
        Assert.True(bytes > 20 * 1024 * 1024,
            $"the fixture graph serialises to {bytes:N0} bytes, which is under Jetty's "
          + "20 MB limit — raise TripleCount or this test proves nothing");

        await fuseki.NewRepository().WriteAsync(g, null, default);

        Assert.Equal(TripleCount, await fuseki.CountAsync($"<{subject}> <{Predicate}> ?c"));
    }

    [SkippableFact]
    public async Task The_same_payload_as_one_request_is_refused_by_the_store()
    {
        // Without this, the test above would keep passing if the chunk size were
        // raised above 20 MB — it would be asserting that writing works, not
        // that splitting is what makes it work.
        Skip.If(fuseki.SkipReason is not null, fuseki.SkipReason);
        var subject = fuseki.NewSubject();

        var g = BuildLargeGraph(subject);
        var fmt = new NTriplesFormatter();
        var sb = new StringBuilder("INSERT DATA { ");
        foreach (var t in g.Triples) sb.Append(fmt.Format(t)).Append(' ');
        sb.Append('}');

        var oneShot = sb.ToString();
        Assert.True(Encoding.UTF8.GetByteCount(oneShot) > 20 * 1024 * 1024);

        await Assert.ThrowsAnyAsync<Exception>(
            () => fuseki.NewRepository().UpdateAsync(oneShot, default));

        // And nothing landed, which is the part that made it dangerous: the
        // caller saw a 500 and the graph was simply missing those triples.
        Assert.Equal(0, await fuseki.CountAsync($"<{subject}> <{Predicate}> ?c"));
    }

    [SkippableFact]
    public async Task A_small_graph_still_goes_in_one_request()
    {
        // The chunking must not change behaviour for ordinary writes.
        Skip.If(fuseki.SkipReason is not null, fuseki.SkipReason);
        var subject = fuseki.NewSubject();

        var g = new VDS.RDF.Graph();
        var s = g.CreateUriNode(new Uri(subject));
        var p = g.CreateUriNode(new Uri(Predicate));
        g.Assert(s, p, g.CreateUriNode(new Uri("http://example.org/mtg#card/one")));

        await fuseki.NewRepository().WriteAsync(g, null, default);

        Assert.Equal(1, await fuseki.CountAsync($"<{subject}> <{Predicate}> ?c"));
    }

    [SkippableFact]
    public async Task An_empty_graph_writes_nothing_and_does_not_fail()
    {
        Skip.If(fuseki.SkipReason is not null, fuseki.SkipReason);
        var subject = fuseki.NewSubject();

        await fuseki.NewRepository().WriteAsync(new VDS.RDF.Graph(), null, default);

        Assert.Equal(0, await fuseki.CountAsync($"<{subject}> ?p ?o"));
    }
}
