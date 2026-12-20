using MtgDeckEngine.Core.Interfaces;
using MtgDeckEngine.Core.Models;
using VDS.RDF;
using static MtgDeckEngine.Graph.DeckRecommendationQueries;

namespace MtgDeckEngine.Graph;

/// <summary>
/// The basic lands a deck's manabase needs, named and looked up.
///
/// Its own class because it is the one piece of deck building with a separate
/// reason to talk to the graph: everything else works from the candidate pool
/// already fetched, while this resolves five fixed card names that may or may
/// not have been ingested.
/// </summary>
internal sealed class BasicLandSource(IGraphRepository repo)
{
    // Synthesise the basic-land manabase in the deck's colour identity. Colourless
    // commanders get Wastes. Copies are distributed as evenly as possible.
    /// <summary>
    /// Synthesise the basic-land manabase in the deck's colour identity,
    /// distributing copies as evenly as the identity allows. Colourless
    /// commanders get Wastes.
    ///
    /// The cards are looked up in the graph rather than invented. Basics are
    /// real cards with real oracle ids and real art, and a made-up id
    /// ("basic-island-0") left every basic in a built deck as a blank tile: no
    /// image on the card, and nothing for a client to fall back to either,
    /// since resolving art by oracle id needs a real one.
    /// </summary>
    public async Task<List<CardRecommendation>> BuildAsync(
        HashSet<char> identity, int count, CancellationToken ct)
    {
        var order = new[] { 'W', 'U', 'B', 'R', 'G' }.Where(identity.Contains).ToList();
        if (order.Count == 0) order.Add('C');                   // colourless → Wastes

        var wanted = order.Select(BasicLandName).Distinct(StringComparer.Ordinal).ToList();
        var known = await LookupAsync(wanted, ct).ConfigureAwait(false);

        var list = new List<CardRecommendation>(count);
        for (var i = 0; i < count; i++)
        {
            var name = BasicLandName(order[i % order.Count]);
            // Fall back to a placeholder only if the card is genuinely missing
            // from the graph — better a blank tile than a short manabase.
            list.Add(known.TryGetValue(name, out var card)
                ? card
                : new CardRecommendation(
                    OracleId: $"basic-{name.ToLowerInvariant()}",
                    Name:     name,
                    Category: "Lands",
                    InclusionPct: null,
                    SynergyScore: null,
                    PriceEur: 0m,
                    TypeLine: $"Basic Land — {name}"));
        }
        return list;
    }

    /// <summary>
    /// Oracle id and art for each named basic land. Priced at zero regardless of
    /// what the graph says: basics come free with the deck, and charging the
    /// budget for 37 of them would distort every build.
    /// </summary>
    private async Task<Dictionary<string, CardRecommendation>> LookupAsync(
        IReadOnlyList<string> names, CancellationToken ct)
    {
        var sparql = BuildBasicsQuery(names);

        var rs = await repo.QueryAsync(sparql, ct).ConfigureAwait(false);
        var map = new Dictionary<string, CardRecommendation>(StringComparer.Ordinal);
        foreach (var row in rs)
        {
            var name = Str(row, "name");
            if (name is null || map.ContainsKey(name)) continue;
            map[name] = new CardRecommendation(
                OracleId:     Str(row, "oracleId") ?? $"basic-{name.ToLowerInvariant()}",
                Name:         name,
                Category:     "Lands",
                InclusionPct: null,
                SynergyScore: null,
                PriceEur:     0m,
                ImageUrl:     Str(row, "imageUrl"),
                TypeLine:     Str(row, "typeLine") ?? $"Basic Land — {name}");
        }
        return map;
    }

    private static string BasicLandName(char code) => code switch
    {
        'W' => "Plains",
        'U' => "Island",
        'B' => "Swamp",
        'R' => "Mountain",
        'G' => "Forest",
        _   => "Wastes",
    };
}
