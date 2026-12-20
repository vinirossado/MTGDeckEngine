using MtgDeckEngine.Core;
using VDS.RDF;
using VDS.RDF.Parsing;
using Xunit;

namespace MtgDeckEngine.IntegrationTests;

/// <summary>
/// What Jena really does with <c>xsd:decimal</c>, measured rather than recalled.
///
/// The repository's own notes described this as "a non-canonical decimal cannot
/// be deleted — <c>DELETE … WHERE</c>, <c>DELETE WHERE</c>, and even
/// <c>DELETE DATA</c> all report success and remove nothing". Against Jena 5.1.0
/// that is not what happens, and the first run of these tests said so by failing
/// the cases that asserted it.
///
/// The real shape is narrower and sharper. Jena canonicalises the stored value,
/// so <c>"60"</c> comes back as <c>"60.0"</c>. When it has done that, a delete
/// that matches the object with a <b>variable</b> no longer finds the triple —
/// while a delete that names the literal still does:
///
/// <code>
/// inserted  stored  DELETE DATA  DELETE WHERE {s p "lit"}  DELETE WHERE {s p ?x}
/// "60"      60.0    removes      removes                   LEAVES IT
/// "1.50"    1.5     removes      removes                   LEAVES IT
/// "0"       0.0     removes      removes                   LEAVES IT
/// "0.45"    0.45    removes      removes                   removes
/// </code>
///
/// That is exactly the production incident, because the variable form is the one
/// delete-before-insert uses — <c>MutableProperties</c> emits
/// <c>DELETE { ?s ?p ?o }</c>. So <see cref="RdfLiterals.Decimal"/> is still
/// required, for a narrower reason than the note claimed.
///
/// None of this is reachable from the unit suite: dotNetRDF's in-memory engine
/// stores the lexical form it was handed and matches it, so every one of these
/// cases passes there whichever way the code is written.
/// </summary>
[Collection(FusekiCollection.Name)]
public sealed class DecimalLiteralTests(FusekiFixture fuseki)
{
    private const string HasPrice = "http://example.org/mtg#hasPriceEur";

    private static string Literal(string lexical) =>
        $"\"{lexical}\"^^<{XmlSpecsHelper.XmlSchemaDataTypeDecimal}>";

    private Task InsertAsync(string subject, string lexical) =>
        fuseki.NewRepository().UpdateAsync(
            $"INSERT DATA {{ <{subject}> <{HasPrice}> {Literal(lexical)} . }}", default);

    private Task DeleteByValueAsync(string subject, string lexical) =>
        fuseki.NewRepository().UpdateAsync(
            $"DELETE DATA {{ <{subject}> <{HasPrice}> {Literal(lexical)} . }}", default);

    /// <summary>The form delete-before-insert actually uses.</summary>
    private Task DeleteByPatternAsync(string subject) =>
        fuseki.NewRepository().UpdateAsync(
            $"DELETE WHERE {{ <{subject}> <{HasPrice}> ?p }}", default);

    private Task<int> CountAsync(string subject) =>
        fuseki.CountAsync($"<{subject}> <{HasPrice}> ?p");

    private Task<string?> StoredAsync(string subject) =>
        fuseki.SelectAsync($"SELECT ?p WHERE {{ <{subject}> <{HasPrice}> ?p }}", "p")
              .ContinueWith(t => t.Result.SingleOrDefault());

    private string Start()
    {
        // Skipped, not passed: no Docker means the axis was not measured, and a
        // vacuous pass is the failure rule 03 exists to prevent.
        Skip.If(fuseki.SkipReason is not null, fuseki.SkipReason);
        return fuseki.NewSubject();
    }

    // ---- what the store does to the lexical form ----

    [SkippableTheory]
    [InlineData("60", "60.0")]
    [InlineData("1.50", "1.5")]
    [InlineData("0", "0.0")]
    [InlineData("0.45", "0.45")]   // already canonical, unchanged
    [InlineData("60.0", "60.0")]
    public async Task The_store_canonicalises_what_it_was_given(string lexical, string canonical)
    {
        // This is why the bug was invisible: you write "60", you read "60.0",
        // and every query looks correct.
        var s = Start();
        await InsertAsync(s, lexical);
        Assert.Equal(canonical, await StoredAsync(s));
    }

    [SkippableTheory]
    [InlineData("60")]
    [InlineData("1.50")]
    [InlineData("0")]
    [InlineData("0.45")]
    public async Task RdfLiterals_Decimal_already_writes_the_canonical_form(string raw)
    {
        // The helper's whole job, checked against the store rather than against
        // a second copy of the formatting rule.
        var s = Start();
        var value = decimal.Parse(raw, System.Globalization.CultureInfo.InvariantCulture);

        await InsertAsync(s, RdfLiterals.Decimal(value));

        Assert.Equal(RdfLiterals.Decimal(value), await StoredAsync(s));
    }

    // ---- the delete that production uses ----

    [SkippableTheory]
    [InlineData("60")]
    [InlineData("1.50")]
    [InlineData("0")]
    public async Task A_non_canonical_price_cannot_be_deleted_by_pattern(string lexical)
    {
        // The actual defect, and the whole reason RdfLiterals.Decimal exists.
        // DELETE WHERE with a variable object reports success and removes
        // nothing, so the next INSERT adds a second price rather than replacing
        // the first.
        var s = Start();
        await InsertAsync(s, lexical);

        await DeleteByPatternAsync(s);

        Assert.Equal(1, await CountAsync(s));
    }

    [SkippableTheory]
    [InlineData("0.45")]
    [InlineData("60.0")]
    [InlineData("1.5")]
    public async Task A_canonical_price_is_deleted_by_pattern(string canonical)
    {
        var s = Start();
        await InsertAsync(s, canonical);

        await DeleteByPatternAsync(s);

        Assert.Equal(0, await CountAsync(s));
    }

    [SkippableTheory]
    [InlineData("60")]
    [InlineData("1.50")]
    [InlineData("0")]
    [InlineData("0.45")]
    public async Task Naming_the_literal_deletes_it_whatever_form_it_was_written_in(string lexical)
    {
        // The half the repository's notes got wrong: DELETE DATA matches on the
        // value, not the lexical form, so it works either way. Worth pinning —
        // it is the difference between "Jena cannot delete these" and "one
        // delete form cannot".
        var s = Start();
        await InsertAsync(s, lexical);

        await DeleteByValueAsync(s, lexical);

        Assert.Equal(0, await CountAsync(s));
    }

    // ---- the incident, end to end ----

    [SkippableFact]
    public async Task Re_ingesting_a_non_canonical_price_accumulates_duplicates()
    {
        // 8,601 of 15,561 priced cards looked like this, and MIN(?price) was
        // quoting whichever was lowest.
        var s = Start();

        await InsertAsync(s, "1.50");
        await DeleteByPatternAsync(s);        // reports success, removes nothing
        await InsertAsync(s, "2.0");

        Assert.Equal(2, await CountAsync(s));

        var min = await fuseki.SelectAsync(
            $"SELECT (MIN(?p) AS ?n) WHERE {{ <{s}> <{HasPrice}> ?p }}", "n");
        Assert.Equal("1.5", Assert.Single(min));
    }

    [SkippableFact]
    public async Task Re_ingesting_through_the_helper_replaces_the_price()
    {
        var s = Start();

        await InsertAsync(s, RdfLiterals.Decimal(1.50m));
        await DeleteByPatternAsync(s);
        await InsertAsync(s, RdfLiterals.Decimal(2m));

        Assert.Equal(1, await CountAsync(s));
        Assert.Equal("2.0", await StoredAsync(s));
    }

    [SkippableFact]
    public async Task A_price_written_through_the_repository_can_be_deleted_by_pattern()
    {
        // The path real ingestion takes: build an IGraph, WriteAsync it, then
        // delete by pattern. Covers the NTriples serialiser as well as the
        // lexical form.
        var s = Start();

        var g = new VDS.RDF.Graph();
        g.Assert(
            g.CreateUriNode(new Uri(s)),
            g.CreateUriNode(new Uri(HasPrice)),
            g.CreateLiteralNode(RdfLiterals.Decimal(60m),
                new Uri(XmlSpecsHelper.XmlSchemaDataTypeDecimal)));

        await fuseki.NewRepository().WriteAsync(g, null, default);
        Assert.Equal(1, await CountAsync(s));

        await DeleteByPatternAsync(s);
        Assert.Equal(0, await CountAsync(s));
    }
}
