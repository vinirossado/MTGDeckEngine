using MtgDeckEngine.Core.Brackets;
using MtgDeckEngine.Core.Interfaces;
using MtgDeckEngine.Core.Models;
using static MtgDeckEngine.Graph.DeckPacking;
using static MtgDeckEngine.Graph.DeckScoring;

namespace MtgDeckEngine.Graph;

/// <summary>
/// Brings a finished list back under its bracket cap.
///
/// Card-level triggers are constrained while building, but two-card infinite
/// combos are a property of card <i>pairs</i> that only Commander Spellbook
/// knows — so a build can honour the Game Changer cap perfectly and still come
/// back cEDH. This evaluates, cuts a minimum hitting set over the reported
/// combos, refills, and re-evaluates.
///
/// Its own class because it is the one part of the build loop that calls out to
/// the bracket service, and because every piece of builder state it needs was
/// already a parameter — extracting it changed no signature.
/// </summary>
internal sealed class BracketCapEnforcer(IBracketService brackets)
{
    /// <summary>
    /// Evaluate the bracket and, if it overshoots the cap because of two-card
    /// infinite combos, break them and try again.
    ///
    /// Combos are the one bracket trigger the builder cannot see while building:
    /// they are a property of card *pairs*, not of any card's flags, and only
    /// Commander Spellbook knows them. So the Game Changer cap could hold
    /// perfectly and the deck still come back cEDH — which it did for Kefka,
    /// whose commander combos with Psychosis Crawler.
    ///
    /// Checking each candidate during the greedy upgrade would mean a network
    /// call per candidate, hundreds per build. Repairing afterwards costs one
    /// extra call per round instead, and converges in one or two.
    /// </summary>
    public async Task<DeckBracket> EnforceAsync(
        string commanderSlug,
        List<CardRecommendation> chosen,
        HashSet<string> inDeck,
        List<CardRecommendation> lands,
        List<CardRecommendation> nonlands,
        IReadOnlyDictionary<string, double> score,
        decimal budget,
        BracketConstraint? constraint,
        DeckBuildQuotas quotas,
        int? maxBracket,
        CancellationToken ct)
    {
        const int maxRepairRounds = 3;

        var bracket = await brackets
            .EvaluateAsync(commanderSlug, chosen.Select(c => c.Name).ToList(), ct)
            .ConfigureAwait(false);

        // Brackets 4 and 5 permit combos, so there is nothing to repair.
        if (maxBracket is not int cap || cap >= 4) return bracket;

        var banned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var round = 0; round < maxRepairRounds; round++)
        {
            if (bracket.Level <= cap) break;
            if (bracket.TwoCardCombos is not { Count: > 0 }) break;   // over cap for some other reason

            // One cut can break several combos at once when they share a card,
            // so choose the smallest set that hits them all rather than cutting
            // each combo's weakest half independently. Every avoided cut is a
            // card the budget paid for and the scorer wanted.
            var inDeckByName = chosen
                .GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            var toCut = ComboBreaker.ChooseCardsToCut(
                bracket.TwoCardCombos,
                isRemovable: name => inDeckByName.ContainsKey(name),
                scoreOf:     name => inDeckByName.TryGetValue(name, out var c)
                                 ? ScoreOf(score, c) : double.MaxValue);

            // Nothing we could remove — every combo runs through the commander,
            // which is not one of the 99. Report the real bracket rather than looping.
            if (toCut.Count == 0) break;

            foreach (var name in toCut)
            {
                if (!inDeckByName.TryGetValue(name, out var victim)) continue;
                banned.Add(victim.Name);
                chosen.Remove(victim);
                inDeck.Remove(victim.OracleId);
            }

            RefillAndUpgrade(chosen, inDeck, lands, nonlands, score, budget, constraint, quotas, banned);

            bracket = await brackets
                .EvaluateAsync(commanderSlug, chosen.Select(c => c.Name).ToList(), ct)
                .ConfigureAwait(false);
        }

        return bracket;
    }
}
