using System.Globalization;
using MtgDeckEngine.Core;
using MtgDeckEngine.Core.Interfaces;
using MtgDeckEngine.Core.Models;
using VDS.RDF;
using VDS.RDF.Parsing;

namespace MtgDeckEngine.Graph;

/// <summary>
/// Verdicts as triples in the saved-decks graph, not as a JSON blob on the deck.
///
/// A blob would round-trip fine and answer nothing. "Which cards has any of my
/// decks rejected, and for what" is a GROUP BY over these triples and a string
/// search over a blob — and the first question this feature raised, after one
/// real run, was why six separate candidate lands all turned out to enter
/// tapped. That is a query, and the shape RDF exists for.
///
/// Each verdict node points <i>at</i> its deck rather than hanging off it. The
/// deck's own overwrite path deletes everything reachable from the deck node, so
/// an inbound edge is what lets a re-saved list keep the review that was done on
/// it; <see cref="DeleteForDeckAsync"/> handles the real delete.
/// </summary>
public sealed class DeckVerdictStore(IGraphRepository repo) : IDeckVerdictStore
{
    private static readonly Uri GraphUri = new(MtgVocab.SavedDecksGraphUri());

    /// <summary>
    /// Separator for the GROUP_CONCAT of missing enablers. A printable sequence
    /// rather than a control character: this travels through a SPARQL string
    /// literal, where a C# escape would arrive as six literal characters.
    /// </summary>
    private const string MissingSeparator = " ~|~ ";

    private static string VerdictUri(string deckId, string card)
        => $"{MtgVocab.Namespace}verdict/{deckId}/{MtgVocab.Slugify(card)}";

    public async Task<int> SaveAsync(
        string deckId,
        IReadOnlyList<CandidateVerdict> accepted,
        CancellationToken cancellationToken = default)
    {
        if (accepted.Count == 0) return 0;

        // Replace per card, not per deck: two reviews of different candidates
        // are cumulative, and wiping the deck's verdicts on every save would
        // reproduce the problem this exists to fix.
        await DeleteCardsAsync(deckId, accepted.Select(v => v.Card), cancellationToken)
            .ConfigureAwait(false);

        var g = new VDS.RDF.Graph();
        var deckNode = g.CreateUriNode(new Uri(MtgVocab.SavedDeckUri(deckId)));
        var reviewedAt = DateTimeOffset.UtcNow;

        foreach (var v in accepted)
        {
            var node = g.CreateUriNode(new Uri(VerdictUri(deckId, v.Card)));

            Assert(g, node, RdfSpecsHelper.RdfType,
                g.CreateUriNode(new Uri(MtgVocab.Class("CardVerdict"))));
            Assert(g, node, MtgVocab.Property("inDeck"), deckNode);
            Assert(g, node, MtgVocab.Property("aboutCardNamed"), g.CreateLiteralNode(v.Card));
            Assert(g, node, MtgVocab.Property("hasStanding"),
                g.CreateLiteralNode(v.Verdict.ToLowerInvariant()));
            // The quote is the load-bearing field: it is what was checked, and
            // it is what lets a reload be re-checked rather than trusted.
            Assert(g, node, MtgVocab.Property("hasEvidence"),
                g.CreateLiteralNode(v.EvidenceFromOracleText));
            Assert(g, node, MtgVocab.Property("producesManaInDeck"),
                Bool(g, v.ProducesManaInThisDeck));
            Assert(g, node, MtgVocab.Property("hasReviewedAt"), DateTime(g, reviewedAt));

            if (v.CastableByTurn is int turn)
                Assert(g, node, MtgVocab.Property("hasCastableByTurn"), Int(g, turn));
            if (!string.IsNullOrWhiteSpace(v.DuplicatesExistingRole))
                Assert(g, node, MtgVocab.Property("duplicatesRole"),
                    g.CreateLiteralNode(v.DuplicatesExistingRole));
            foreach (var missing in v.RequiresMissingEnabler)
                if (!string.IsNullOrWhiteSpace(missing))
                    Assert(g, node, MtgVocab.Property("requiresMissing"),
                        g.CreateLiteralNode(missing));
        }

        await repo.WriteAsync(g, GraphUri, cancellationToken).ConfigureAwait(false);
        return accepted.Count;
    }

    public async Task<IReadOnlyList<CandidateVerdict>> LoadAsync(
        string deckId, CancellationToken cancellationToken = default)
    {
        // GROUP_CONCAT the missing enablers rather than selecting them flat: a
        // verdict naming three of them would otherwise come back as three rows
        // and be rebuilt three times, each carrying one of the three.
        var sparql = $@"
PREFIX mtg: <{MtgVocab.Namespace}>

SELECT ?card ?standing ?evidence ?producesMana ?turn ?role
       (GROUP_CONCAT(DISTINCT ?missing; SEPARATOR='{MissingSeparator}') AS ?missingAll)
WHERE {{
  GRAPH <{GraphUri}> {{
    ?v mtg:inDeck              <{MtgVocab.SavedDeckUri(deckId)}> ;
       mtg:aboutCardNamed      ?card ;
       mtg:hasStanding         ?standing ;
       mtg:hasEvidence         ?evidence ;
       mtg:producesManaInDeck  ?producesMana .
    OPTIONAL {{ ?v mtg:hasCastableByTurn ?turn }}
    OPTIONAL {{ ?v mtg:duplicatesRole    ?role }}
    OPTIONAL {{ ?v mtg:requiresMissing   ?missing }}
  }}
}}
GROUP BY ?card ?standing ?evidence ?producesMana ?turn ?role
ORDER BY ?card";

        var rows = await repo.QueryAsync(sparql, cancellationToken).ConfigureAwait(false);

        return rows.Select(r => new CandidateVerdict(
            Card:                   Str(r, "card") ?? "",
            ProducesManaInThisDeck: Str(r, "producesMana") is { } m
                                        && bool.TryParse(m, out var b) && b,
            CastableByTurn:         Str(r, "turn") is { } t
                                        && int.TryParse(t, NumberStyles.Integer,
                                            CultureInfo.InvariantCulture, out var i) ? i : null,
            DuplicatesExistingRole: Str(r, "role"),
            RequiresMissingEnabler: Split(Str(r, "missingAll")),
            Verdict:                Str(r, "standing") ?? "unsure",
            EvidenceFromOracleText: Str(r, "evidence") ?? ""))
            .Where(v => v.Card.Length > 0)
            .ToList();
    }

    public Task DeleteForDeckAsync(string deckId, CancellationToken cancellationToken = default)
        => repo.UpdateAsync($@"
PREFIX mtg: <{MtgVocab.Namespace}>

DELETE {{ GRAPH <{GraphUri}> {{ ?v ?p ?o }} }}
WHERE  {{ GRAPH <{GraphUri}> {{
  ?v mtg:inDeck <{MtgVocab.SavedDeckUri(deckId)}> . ?v ?p ?o }} }}", cancellationToken);

    private Task DeleteCardsAsync(
        string deckId, IEnumerable<string> cards, CancellationToken cancellationToken)
    {
        var values = string.Join(" ", cards
            .Select(c => VerdictUri(deckId, c))
            .Distinct(StringComparer.Ordinal)
            .Select(u => $"<{u}>"));

        return repo.UpdateAsync($@"
DELETE {{ GRAPH <{GraphUri}> {{ ?v ?p ?o }} }}
WHERE  {{ GRAPH <{GraphUri}> {{ VALUES ?v {{ {values} }} ?v ?p ?o }} }}", cancellationToken);
    }

    private static IReadOnlyList<string> Split(string? concatenated)
        => string.IsNullOrEmpty(concatenated)
            ? []
            : concatenated.Split(MissingSeparator, StringSplitOptions.RemoveEmptyEntries
                                                 | StringSplitOptions.TrimEntries);

    private static void Assert(IGraph g, INode subj, string predicate, INode obj)
        => g.Assert(subj, g.CreateUriNode(new Uri(predicate)), obj);

    private static ILiteralNode Int(IGraph g, int i)
        => g.CreateLiteralNode(i.ToString(CultureInfo.InvariantCulture),
            new Uri(XmlSpecsHelper.XmlSchemaDataTypeInteger));

    private static ILiteralNode Bool(IGraph g, bool b)
        => g.CreateLiteralNode(b ? "true" : "false",
            new Uri(XmlSpecsHelper.XmlSchemaDataTypeBoolean));

    private static ILiteralNode DateTime(IGraph g, DateTimeOffset at)
        => g.CreateLiteralNode(at.ToString("o", CultureInfo.InvariantCulture),
            new Uri(XmlSpecsHelper.XmlSchemaDataTypeDateTime));

    private static string? Str(VDS.RDF.Query.ISparqlResult row, string var)
        => row.HasBoundValue(var) && row[var] is ILiteralNode lit ? lit.Value : null;
}
