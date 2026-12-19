using Microsoft.Extensions.Logging;
using MtgDeckEngine.Core;
using MtgDeckEngine.Core.Brackets;
using MtgDeckEngine.Core.Interfaces;
using MtgDeckEngine.Core.Models;
using MtgDeckEngine.Ingestion.Http;
using System.Text;
using VDS.RDF;

namespace MtgDeckEngine.Ingestion;

/// <summary>
/// Finds cards the deck does not run that the format wins with.
///
/// Separate from <see cref="DeckUpgradeService"/> because it answers a different
/// question from a different source: the swaps there are forced by a price cap
/// or a ban and read card facts out of Scryfall, while this reads tournament
/// frequency out of the graph and nothing forces any of it.
/// </summary>
/// <param name="resolve">
/// The caller's own card resolution, passed in so both paths describe a card
/// identically — two resolvers would disagree on price or role eventually.
/// </param>
public sealed class GeneralUpgradeFinder(
    IGraphRepository graph,
    ScryfallBulkCache cache,
    Func<string, DeckCardFact> resolve)
{
    /// <summary>
    /// Cards the deck does not run that win games in this format, ranked by how
    /// many ingested tournament decks play them.
    ///
    /// The first attempt at this ranked the deck's own cards by how much their
    /// function labels overlapped the union of every label in the deck, and
    /// proposed replacing the worst. That is unsound, and not by a tuning
    /// margin: similarity to a union punishes specialisation, so the deck's most
    /// singular cards — its sweeper, its one big threat — scored zero and were
    /// offered up first, to be replaced by whatever vanilla card shared their
    /// emptiness. It recommended cutting Sol Ring.
    ///
    /// Tournament frequency is a real signal and the graph already holds it. Its
    /// limits are worth stating rather than hiding: it is popularity across
    /// every deck of the format, so it favours generically strong cards over
    /// ones that fit a specific archetype, and it says nothing about what the
    /// card would replace. That is why this returns candidates to judge and
    /// never names a card to cut.
    /// </summary>
    public async Task<List<CardSwap>> FindAsync(
        IReadOnlySet<string>? identity,
        IReadOnlySet<string> inDeck,
        DeckUpgradeRequest request,
        List<string> notes,
        VerdictIndex verdicts,
        List<RejectedCandidate> rejected,
        CancellationToken ct)
    {
        var rows = await graph.QueryAsync(StaplesQuery(identity, request.MaxCardPriceEur), ct)
            .ConfigureAwait(false);

        var picks = new List<SwapCandidate>();
        foreach (var row in rows)
        {
            var name = (row["name"] as ILiteralNode)?.Value;
            if (name is null || inDeck.Contains(name)) continue;
            if (!cache.TryGetByName(name, out var sc) || !sc.IsPlayableCard) continue;

            var fact = resolve(name);
            var decks = int.TryParse((row["decks"] as ILiteralNode)?.Value, out var d) ? d : 0;

            picks.Add(new SwapCandidate(
                Name:                fact.Name,
                PriceEur:            fact.PriceEur,
                TypeLine:            fact.TypeLine,
                OracleText:          fact.OracleText,
                FirstReleasedAt:     fact.FirstReleasedAt,
                IsGameChanger:       fact.IsGameChanger,
                GameChangerCategory: fact.GameChangerCategory,
                ManaOutput:          CardFunctions.ManaOutput(fact.OracleText),
                Score:               decks,
                Rationale:           [$"played in {decks:N0} ingested tournament decks of this format"]));

            if (picks.Count >= request.GeneralUpgrades) break;
        }

        var (keptPicks, cutPicks) = verdicts.Partition(picks, p => p.Name, p => p.Score);
        rejected.AddRange(cutPicks);
        picks = keptPicks.Select(verdicts.Annotate).ToList();

        if (picks.Count == 0) return [];

        notes.Add(
            "General upgrades are ranked by how many tournament decks play the card, which is "
          + "popularity across the whole format rather than fit with this deck's plan — and the "
          + "ranking says nothing about what any of them would replace. Treat them as a shortlist "
          + "to judge, not as swaps.");

        var gameChangers = picks.Count(p => p.IsGameChanger);
        if (gameChangers > 0)
            notes.Add(
                $"{gameChangers} of them are Game Changers, so adding one moves the deck's bracket. "
              + "Check the Permanent Fast Mana count in particular — Bracket 4 allows three.");

        // One synthetic swap carrying the whole shortlist: these are additions,
        // and naming a card to cut for them would be the engine deciding
        // something only the pilot can.
        return
        [
            new CardSwap(
                Out: new DeckCardFact("(an open slot)", 1, false, Resolved: false),
                Reason: "Not forced by price or a ban — cards this format wins with that the deck does not run.",
                In: picks)
        ];
    }

    /// <summary>
    /// Colour-identity-compatible cards ranked by distinct ingested decks.
    ///
    /// Both aggregates sit in their own subquery. A card node carries many price
    /// and category triples, so joining them in one pattern multiplies the rows
    /// and the deck count comes back as a multiple of the truth.
    /// </summary>
    private static string StaplesQuery(IReadOnlySet<string>? identity, decimal? maxPriceEur)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"PREFIX mtg: <{MtgVocab.Namespace}>");
        sb.AppendLine("SELECT ?name ?decks WHERE {");
        sb.AppendLine("  { SELECT ?card (COUNT(DISTINCT ?deck) AS ?decks) WHERE {");
        sb.AppendLine("      ?deck a mtg:Deck ; mtg:containsCard ?card .");
        sb.AppendLine("    } GROUP BY ?card }");
        sb.AppendLine("  ?card mtg:hasName ?name .");

        if (identity is { Count: 0 })
        {
            sb.AppendLine("  FILTER NOT EXISTS { ?card mtg:hasColorIdentity ?ci }");
        }
        else if (identity is not null)
        {
            var allowed = string.Join(" ",
                identity.Select(c => $"<{MtgVocab.ColorUri(c)}>"));
            sb.AppendLine("  FILTER NOT EXISTS {");
            sb.AppendLine("    ?card mtg:hasColorIdentity ?ci .");
            sb.AppendLine($"    FILTER(?ci NOT IN ({allowed.Replace(" ", ", ")}))");
            sb.AppendLine("  }");
        }

        if (maxPriceEur is { } cap)
        {
            sb.AppendLine("  { SELECT ?card (MIN(?p) AS ?eur) WHERE { ?card mtg:hasPriceEur ?p } GROUP BY ?card }");
            sb.AppendLine($"  FILTER(?eur <= {RdfLiterals.Decimal(cap)})");
        }

        sb.AppendLine("} ORDER BY DESC(?decks) LIMIT 200");
        return sb.ToString();
    }
}
