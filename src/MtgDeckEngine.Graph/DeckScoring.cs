using MtgDeckEngine.Core.Brackets;
using MtgDeckEngine.Core.Models;
using static MtgDeckEngine.Graph.DeckPacking;

namespace MtgDeckEngine.Graph;

/// <summary>
/// What a card is worth to a deck, and how a named theme moves quota slots.
///
/// Arithmetic over a pool that has already been fetched — the shrunk win-rate
/// blend, the theme bonus, the colour identity, the slot shift. Nothing here
/// issues a query.
/// </summary>
internal static class DeckScoring
{
    /// <summary>
    /// Slots a theme may move between roles. Enough to change the deck's shape,
    /// bounded so a themed build is still a functioning Commander deck rather
    /// than sixty wheels and no way to win.
    /// </summary>
    internal const int MaxThemeSlotShift = 14;

    /// <summary>
    /// Shift slots toward the roles a theme's cards actually occupy.
    ///
    /// Scoring alone cannot do this. The upgrade pass only swaps a card for
    /// another in the same role, and the quotas fix how many slots each role
    /// gets — so a theme bonus decides *which* card fills a draw slot but never
    /// creates another one. Asking for wheels on a 10-draw profile got exactly
    /// ten wheels whether you asked or not.
    ///
    /// Slots are taken from the roles with no theme presence, never from lands:
    /// a themed deck that cannot cast its spells is not what was asked for.
    /// </summary>
    internal static DeckBuildQuotas ApplyThemeToQuotas(
        DeckBuildQuotas quotas,
        IReadOnlyList<CardRecommendation> pool,
        IReadOnlyList<DeckTheme>? themes)
    {
        if (themes is not { Count: > 0 }) return quotas;

        var matching = pool.Where(c => themes.Any(t => t.Matches(c.OracleText))).ToList();
        if (matching.Count == 0) return quotas;

        var byRole = matching
            .GroupBy(NonlandBucket)
            .Where(g => g.Key != DeckBucket.Lands)
            .ToDictionary(g => g.Key, g => g.Count());
        if (byRole.Count == 0) return quotas;

        var current = new Dictionary<DeckBucket, int>
        {
            [DeckBucket.Ramp]      = quotas.Ramp,
            [DeckBucket.Draw]      = quotas.Draw,
            [DeckBucket.Removal]   = quotas.Removal,
            [DeckBucket.Creatures] = quotas.Creatures,
            [DeckBucket.Other]     = quotas.Other,
        };

        // Give each theme-bearing role as many extra slots as it has cards to
        // fill them with, up to the overall shift budget.
        var shifted = 0;
        foreach (var (role, available) in byRole.OrderByDescending(kv => kv.Value))
        {
            var room = Math.Min(available - current[role], MaxThemeSlotShift - shifted);
            if (room <= 0) continue;
            current[role] += room;
            shifted += room;
            if (shifted >= MaxThemeSlotShift) break;
        }
        if (shifted == 0) return quotas;

        // Pay for it from roles the theme does not touch, largest first, never
        // dropping one below a floor that keeps the deck playable.
        const int roleFloor = 4;
        var donors = current.Keys
            .Where(r => !byRole.ContainsKey(r))
            .OrderByDescending(r => current[r])
            .ToList();
        var owed = shifted;
        foreach (var role in donors)
        {
            if (owed <= 0) break;
            var take = Math.Min(owed, Math.Max(0, current[role] - roleFloor));
            current[role] -= take;
            owed -= take;
        }
        // Anything still owed comes off the boosted roles again, so the total
        // stays at 99 rather than quietly growing the deck.
        if (owed > 0)
            foreach (var role in byRole.Keys.OrderByDescending(r => current[r]))
            {
                if (owed <= 0) break;
                var take = Math.Min(owed, Math.Max(0, current[role] - roleFloor));
                current[role] -= take;
                owed -= take;
            }

        return quotas with
        {
            Ramp      = current[DeckBucket.Ramp],
            Draw      = current[DeckBucket.Draw],
            Removal   = current[DeckBucket.Removal],
            Creatures = current[DeckBucket.Creatures],
            Other     = current[DeckBucket.Other],
        };
    }

    /// <summary>
    /// Added to a card's score when it matches a requested theme. Tuned so a
    /// matching card outranks a non-matching one of clearly better pedigree,
    /// without swamping the win-rate signal entirely.
    /// </summary>
    internal const double ThemeBonus = 0.25;

    // How strongly a card's observed record is pulled toward the pool average.
    // In units of games: a card with PriorGames games of evidence sits halfway
    // between its own record and the pool mean. Commander tournament samples are
    // small (a card in 3 decks might be 9-2 by luck), so this keeps low-evidence
    // cards from topping the ranking.
    internal const double PriorGames = 20.0;

    /// <summary>
    /// Per-card score used to rank upgrades, 0–1. The dominant term is the
    /// shrunk tournament win rate of the decks that played the card; top-cut
    /// volume, EDHREC inclusion and synergy fill in where match records are
    /// thin or absent.
    /// </summary>
    internal static Dictionary<string, double> BuildScoreMap(
        IReadOnlyList<CardRecommendation> pool,
        IReadOnlyList<DeckTheme>? themes = null)
    {
        // Pool-wide prior: the aggregate win rate across every card with a
        // record. Falls back to 0.5 when the graph has no tournament data.
        double totalWins = 0, totalGames = 0;
        foreach (var c in pool)
        {
            totalWins  += c.TournamentWins ?? 0;
            totalGames += c.TournamentGames ?? 0;
        }
        var poolMean = totalGames > 0 ? totalWins / totalGames : 0.5;

        double maxTop = 0, maxIncl = 0, maxSyn = 0;
        foreach (var c in pool)
        {
            maxTop  = Math.Max(maxTop,  c.TopCutAppearances ?? 0);
            maxIncl = Math.Max(maxIncl, (double)(c.InclusionPct ?? 0m));
            maxSyn  = Math.Max(maxSyn,  Math.Max(0, (double)(c.SynergyScore ?? 0m)));
        }

        var map = new Dictionary<string, double>(pool.Count, StringComparer.Ordinal);
        foreach (var c in pool)
        {
            var games = (double)(c.TournamentGames ?? 0);
            var wins  = (double)(c.TournamentWins ?? 0);

            // Bayesian shrinkage toward the pool mean. With no games this is
            // exactly poolMean, so a card with no record is neither rewarded
            // nor punished — it just leans on the other signals below.
            var shrunk = (wins + PriorGames * poolMean) / (games + PriorGames);

            // Re-centre on the pool mean and rescale to 0–1 so that "average
            // win rate" sits at 0.5 and the spread actually separates cards.
            // Without this every card clusters near poolMean and the term
            // stops discriminating.
            var winTerm = Math.Clamp(0.5 + (shrunk - poolMean) * 2.0, 0.0, 1.0);

            // Confidence in that term: 0 with no games, approaching 1 as the
            // sample grows past the prior. Low-evidence cards therefore fall
            // back to popularity rather than to a noisy win rate.
            var confidence = games / (games + PriorGames);

            var top  = maxTop  > 0 ? (c.TopCutAppearances ?? 0) / maxTop : 0;
            var incl = maxIncl > 0 ? (double)(c.InclusionPct ?? 0m) / maxIncl : 0;
            var syn  = maxSyn  > 0 ? Math.Max(0, (double)(c.SynergyScore ?? 0m)) / maxSyn : 0;

            // The win term claims weight in proportion to its confidence; the
            // rest of that weight reverts to the popularity signals.
            var evidenceWeight = 0.50 * confidence;
            var popularityWeight = 0.50 - evidenceWeight;

            var baseScore =
                  evidenceWeight   * winTerm
                + popularityWeight * top
                + 0.30 * top
                + 0.15 * incl
                + 0.05 * syn;

            // A theme is a preference, not a filter. The bonus is large enough
            // to lift a matching mid-tier card over a non-matching good one —
            // which is the whole point of asking — but a card matching nothing
            // keeps its full base score, so the deck degrades into a normal
            // build rather than collapsing when a theme is thin.
            var matched = themes is { Count: > 0 }
                       && themes.Any(t => t.Matches(c.OracleText));
            map[c.OracleId] = matched ? baseScore + ThemeBonus : baseScore;
        }
        return map;
    }

    internal static HashSet<char> DeckColorIdentity(IReadOnlyList<CardRecommendation> pool)
    {
        var colors = new HashSet<char>();
        foreach (var c in pool)
        {
            if (string.IsNullOrEmpty(c.ColorIdentity)) continue;
            foreach (var part in c.ColorIdentity.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (part.Length == 1 && "WUBRG".Contains(part[0]))
                    colors.Add(part[0]);
        }
        return colors;
    }
}
