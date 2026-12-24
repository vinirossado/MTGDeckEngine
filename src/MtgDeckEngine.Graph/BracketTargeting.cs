using MtgDeckEngine.Core.Brackets;
using MtgDeckEngine.Core.Models;
using static MtgDeckEngine.Graph.DeckPacking;

namespace MtgDeckEngine.Graph;

/// <summary>
/// Builds <i>towards</i> a bracket instead of merely staying under it.
///
/// <c>maxBracket</c> is a ceiling, and the builder honoured it by never
/// exceeding it — which is not what someone picking "4 — High-Power" is asking
/// for. Measured across four commanders at EUR 300 to EUR 2000, three never
/// moved: the Ur-Sphinx had eleven Game Changers in its pool and took one at
/// every budget, Neriv had eight and took none. Budget was never the binding
/// constraint; the scorer was, because it ranks on function overlap, mana
/// output and curve, and a Game Changer looks to it like any other card in its
/// role.
///
/// So the bracket signal is applied directly here rather than folded into the
/// score, where it would distort every other build.
/// </summary>
internal static class BracketTargeting
{
    /// <summary>
    /// Bracket 4 is reached at four Game Changers (<c>&gt; 3</c>) or at one
    /// Permanent Fast Mana one; bracket 3 at one. Filling to the constraint's
    /// own maximum therefore reaches the target whenever the pool and the budget
    /// allow it, and stops exactly where the next bracket would begin.
    /// </summary>
    internal static IReadOnlySet<string> AddGameChangers(
        List<CardRecommendation> chosen,
        HashSet<string> inDeck,
        List<CardRecommendation> nonlands,
        IReadOnlyDictionary<string, double> score,
        decimal budget,
        BracketConstraint constraint,
        ref decimal running)
    {
        var placed = new HashSet<string>(StringComparer.Ordinal);
        if (constraint.MaxGameChangers is 0 or int.MaxValue) return placed;

        var have = chosen.Count(c => IsGameChanger(constraint, c));
        var haveFast = chosen.Count(c => constraint.IsFastManaGameChanger(c.Name));

        // Most-played first: inclusion is the only signal that says a Game
        // Changer is actually wanted in *this* commander's decks, and the score
        // map cannot say it.
        var wanted = nonlands
            .Where(c => !inDeck.Contains(c.OracleId) && IsGameChanger(constraint, c))
            .OrderByDescending(c => c.InclusionPct ?? 0m)
            .ThenBy(c => c.PriceEur ?? 0m)
            .ToList();

        foreach (var candidate in wanted)
        {
            if (have >= constraint.MaxGameChangers) break;

            var fast = constraint.IsFastManaGameChanger(candidate.Name);
            if (fast && haveFast >= constraint.MaxFastManaGameChangers) continue;

            var victim = CheapestWorstInRole(chosen, score, constraint, candidate);
            if (victim < 0) continue;

            var delta = (candidate.PriceEur ?? 0m) - (chosen[victim].PriceEur ?? 0m);
            if (running + delta > budget) continue;

            inDeck.Remove(chosen[victim].OracleId);
            running += delta;
            chosen[victim] = candidate;
            inDeck.Add(candidate.OracleId);

            have++;
            if (fast) haveFast++;
            placed.Add(candidate.OracleId);
        }

        return placed;
    }

    /// <summary>
    /// The weakest card the swap may take, or -1 when there is none.
    ///
    /// Same role, so the quotas still describe the deck afterwards — a Game
    /// Changer that displaces a land would leave the manabase short, and the
    /// quotas are what size it. Lands, basics and other Game Changers are off
    /// limits for the same reason: the first two break the mana, the third
    /// trades a card for no bracket movement.
    /// </summary>
    private static int CheapestWorstInRole(
        List<CardRecommendation> chosen,
        IReadOnlyDictionary<string, double> score,
        BracketConstraint constraint,
        CardRecommendation candidate)
    {
        var role = NonlandBucket(candidate);
        var best = -1;
        var worst = double.MaxValue;

        for (var i = 0; i < chosen.Count; i++)
        {
            var c = chosen[i];
            if (IsLand(c) || IsGameChanger(constraint, c)) continue;
            if (NonlandBucket(c) != role) continue;

            var s = ScoreOf(score, c);
            if (s >= worst) continue;
            worst = s;
            best = i;
        }

        return best;
    }
}
