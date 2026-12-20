using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using MtgDeckEngine.Ingestion.Http;
using Xunit;

namespace MtgDeckEngine.UnitTests;

/// <summary>
/// Telling a gate apart from a glitch.
///
/// EDHTop16's production endpoint answers every plain-text query with "Only
/// persisted queries are allowed in production". That is a standing condition —
/// no retry will clear it — and for months it was handled as an ordinary
/// failure: a warning, a `false` in the summary, and an ingest that looked
/// successful at a glance while the source returned nothing on every run.
///
/// These pin the distinction, with the HTTP stubbed. A test that asked the real
/// endpoint would be asserting someone else's deployment.
/// </summary>
public class EdhTop16AvailabilityTests
{
    private sealed class StubHandler(string json, HttpStatusCode status = HttpStatusCode.OK)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(status)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
    }

    private static EdhTop16Client ClientReturning(string json) => new(
        new HttpClient(new StubHandler(json))
        {
            BaseAddress = new Uri("https://edhtop16.test/api/graphql"),
        },
        NullLogger<EdhTop16Client>.Instance);

    /// <summary>The message the live endpoint really returns.</summary>
    private const string RealRefusal =
        """{"errors":["Only persisted queries are allowed in production. Plain text queries are disabled."]}""";

    // ---- the predicate ----

    [Theory]
    [InlineData("Only persisted queries are allowed in production. Plain text queries are disabled.")]
    [InlineData("only persisted queries are allowed")]      // casing varies
    [InlineData("Only persisted query operations are permitted")]
    public void The_persisted_query_refusal_is_recognised(string message)
        => Assert.True(EdhTop16UnavailableException.IsPersistedQueryRefusal(message));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Cannot query field \"winRate\" on type \"Commander\".")]
    [InlineData("Variable \"$name\" of required type \"String!\" was not provided.")]
    // Apollo's APQ handshake code, deliberately NOT matched: it means "I do not
    // know this hash, resend the full query", which is a different situation
    // from the server refusing full queries outright. Matching it would label a
    // negotiable state as a permanent one.
    [InlineData("PersistedQueryNotFound")]
    public void An_ordinary_query_error_is_not_mistaken_for_the_gate(string? message)
        => Assert.False(EdhTop16UnavailableException.IsPersistedQueryRefusal(message));

    // ---- what the client throws ----

    [Fact]
    public async Task The_refusal_surfaces_as_unavailable_rather_than_a_generic_failure()
        => await Assert.ThrowsAsync<EdhTop16UnavailableException>(
            () => ClientReturning(RealRefusal).GetCommanderStatsAsync(
                "xyris-the-writhing-storm", EdhTop16TimePeriod.ALL_TIME, default));

    [Fact]
    public async Task An_ordinary_graphql_error_stays_an_ordinary_failure()
    {
        // The two must not collapse into one type: a schema change is worth
        // retrying after a fix, and the gate never is.
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => ClientReturning("""{"errors":["Cannot query field \"nope\"."]}""")
                .GetCommanderStatsAsync("xyris", EdhTop16TimePeriod.ALL_TIME, default));

        Assert.IsNotType<EdhTop16UnavailableException>(ex);
    }

    [Fact]
    public void The_message_says_what_to_do_about_it()
    {
        // An exception that only states the problem leaves the operator where
        // the swallowed warning did. This one names the setting and where
        // access comes from.
        var message = new EdhTop16UnavailableException("Plain text queries are disabled.").Message;

        Assert.Contains("EnableEdhTop16", message, StringComparison.Ordinal);
        Assert.Contains("edhtop16.com/about", message, StringComparison.Ordinal);
        Assert.Contains("TopDeck", message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_message_keeps_the_detail_the_server_gave()
        => Assert.Contains(
            "Plain text queries are disabled.",
            new EdhTop16UnavailableException("Plain text queries are disabled.").Message,
            StringComparison.Ordinal);
}
