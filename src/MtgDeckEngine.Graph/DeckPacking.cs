using MtgDeckEngine.Core.Brackets;
using MtgDeckEngine.Core.Models;

namespace MtgDeckEngine.Graph;

/// <summary>Which quota slot a card competes for.</summary>
internal enum DeckBucket { Lands, Ramp, Draw, Removal, Creatures, Other }

/// <summary>
/// Filling the 99 slots: taking cards into quotas, refilling after a cut, and
/// the upgrade pass that spends leftover budget.
///
/// Pure functions over a pool and a budget — nothing here touches the
/// repository or Commander Spellbook, which is what made it separable.
/// Consumed with <c>using static</c>, so the call sites are unchanged.
/// </summary>
internal static class DeckPacking
{
    /// <summary>
    /// Top the deck back up to 99 after cards were cut, then re-run the upgrade
    /// pass. <paramref name="banned"/> holds names that must not come back —
    /// without it the upgrade would immediately re-pick the combo piece it just
    /// removed, since that is exactly the card it rates highest.
    /// </summary>
    internal static void RefillAndUpgrade(
        List<CardRecommendation> chosen,
        HashSet<string> inDeck,
        List<CardRecommendation> lands,
        List<CardRecommendation> nonlands,
        IReadOnlyDictionary<string, double> score,
        decimal budget,
        BracketConstraint? constraint,
        DeckBuildQuotas quotas,
        IReadOnlySet<string> banned)
    {
        var running = chosen.Sum(c => c.PriceEur ?? 0m);

        foreach (var card in nonlands
                     .Where(c => !banned.Contains(c.Name))
                     .OrderBy(c => c.PriceEur ?? 0m))
        {
            if (chosen.Count >= quotas.Sum) break;
            if (constraint is not null && IsBannedByBracket(constraint, card)) continue;
            TryTake(card, budget, chosen, inDeck, ref running);
        }

        UpgradeWithinBudget(
            chosen, inDeck, lands,
            nonlands.Where(c => !banned.Contains(c.Name)).ToList(),
            score, budget, constraint, ref running);
    }

    internal static bool TryTake(
        CardRecommendation card, decimal budget,
        List<CardRecommendation> chosen, HashSet<string> inDeck, ref decimal running)
    {
        if (!inDeck.Add(card.OracleId)) return false;
        var price = card.PriceEur ?? 0m;
        if (running + price > budget) { inDeck.Remove(card.OracleId); return false; }
        chosen.Add(card);
        running += price;
        return true;
    }

    // Greedy knapsack-style upgrade: each round pick the affordable improving
    // swap with the best score-gain-per-euro and apply it. Lands upgrade to
    // nonbasic lands from the pool; nonland cards upgrade within their role.
    /// <param name="protectedOracleIds">
    /// Cards the pass must not swap out. The score cannot see why a Game
    /// Changer is in the deck, so without this the bracket-targeting pass adds
    /// them and this one immediately trades them away for whatever scores
    /// higher — which is exactly what happened: ten added, nought surviving.
    /// </param>
    internal static void UpgradeWithinBudget(
        List<CardRecommendation> chosen, HashSet<string> inDeck,
        List<CardRecommendation> lands, List<CardRecommendation> nonlands,
        IReadOnlyDictionary<string, double> score, decimal budget,
        BracketConstraint? constraint, ref decimal running,
        IReadOnlySet<string>? protectedOracleIds = null)
    {
        const int maxRounds = 400;
        // Game Changers are capped per bracket rather than banned, so the count
        // has to be tracked as the deck changes. (Cards the bracket bans outright
        // were already dropped from the pool.)
        var gameChangers = constraint is null
            ? 0
            : chosen.Count(c => IsGameChanger(constraint, c));
        for (var round = 0; round < maxRounds; round++)
        {
            int bestOut = -1;
            CardRecommendation? bestIn = null;
            var bestValue = 0.0;

            for (var i = 0; i < chosen.Count; i++)
            {
                var outCard = chosen[i];
                if (protectedOracleIds?.Contains(outCard.OracleId) == true) continue;
                var outScore = ScoreOf(score, outCard);
                var candidates = IsLand(outCard) ? lands : NonlandsInRole(nonlands, outCard);
                foreach (var inCard in candidates)
                {
                    if (inDeck.Contains(inCard.OracleId)) continue;
                    // Respect the Game Changer budget: swapping a plain card for
                    // a Game Changer is only allowed while under the cap.
                    if (constraint is not null
                        && IsGameChanger(constraint, inCard)
                        && !IsGameChanger(constraint, outCard)
                        && gameChangers >= constraint.MaxGameChangers) continue;
                    var gain = ScoreOf(score, inCard) - outScore;
                    if (gain <= 0) continue;
                    var deltaCost = (inCard.PriceEur ?? 0m) - (outCard.PriceEur ?? 0m);
                    if (running + deltaCost > budget) continue;
                    // Prefer free/cheap gains: value = score gain per euro spent
                    // (deltaCost ≤ 0 is treated as maximally efficient).
                    var value = deltaCost <= 0 ? gain * 1_000_000 : gain / (double)deltaCost;
                    if (value > bestValue)
                    {
                        bestValue = value;
                        bestOut = i;
                        bestIn = inCard;
                    }
                }
            }

            if (bestIn is null || bestOut < 0) break;
            var replaced = chosen[bestOut];
            if (constraint is not null)
            {
                if (IsGameChanger(constraint, bestIn)) gameChangers++;
                if (IsGameChanger(constraint, replaced)) gameChangers--;
            }
            inDeck.Remove(replaced.OracleId);
            inDeck.Add(bestIn.OracleId);
            running += (bestIn.PriceEur ?? 0m) - (replaced.PriceEur ?? 0m);
            chosen[bestOut] = bestIn;
        }
    }

    // Prefer Scryfall's per-card flag — it tracks WotC's list automatically.
    // The curated name list in BracketEvaluator only backstops cards ingested
    // before the flag existed in the graph.
    internal static bool IsGameChanger(BracketConstraint c, CardRecommendation card)
        => card.IsGameChanger || c.IsGameChanger(card.Name);

    internal static bool IsBannedByBracket(BracketConstraint c, CardRecommendation card)
        => (c.MaxGameChangers == 0 && IsGameChanger(c, card)) || c.IsBanned(card.Name);

    internal static IEnumerable<CardRecommendation> NonlandsInRole(
        List<CardRecommendation> nonlands, CardRecommendation outCard)
    {
        var role = NonlandBucket(outCard);
        return nonlands.Where(c => NonlandBucket(c) == role);
    }

    internal static double ScoreOf(IReadOnlyDictionary<string, double> score, CardRecommendation c)
        => score.TryGetValue(c.OracleId, out var s) ? s : 0.0;

    internal static bool IsLand(CardRecommendation c)
        => (c.TypeLine ?? "").Contains("Land", StringComparison.OrdinalIgnoreCase)
        || (c.Category ?? "").Contains("land", StringComparison.OrdinalIgnoreCase);

    internal static bool IsBasicLand(CardRecommendation c)
        => (c.TypeLine ?? "").Contains("Basic", StringComparison.OrdinalIgnoreCase);

    // Roles the quota model cares about, for nonland cards. EDHREC's free-form
    // labels ("Top Cards" / "High Synergy") collapse to "Other".

    /// <summary>
    /// Maps a card to the quota bucket it fills.
    ///
    /// This used to match "ramp", "card draw" and "removal" against the EDHREC
    /// category. Those labels do not exist — EDHREC's commander sections are
    /// card types (Instants, Sorceries, Mana Artifacts) — so the three buckets
    /// were always empty and every nonland non-creature became Other. The
    /// ramp/draw/removal figures in every strategy profile did nothing.
    /// </summary>
    internal static DeckBucket NonlandBucket(CardRecommendation card)
        => CardRoleClassifier.Classify(card.TypeLine, card.OracleText) switch
        {
            CardRole.Ramp     => DeckBucket.Ramp,
            CardRole.Draw     => DeckBucket.Draw,
            CardRole.Removal  => DeckBucket.Removal,
            CardRole.Creature => DeckBucket.Creatures,
            CardRole.Land     => DeckBucket.Lands,
            _                 => DeckBucket.Other,
        };

    internal static int QuotaFor(DeckBuildQuotas q, DeckBucket b) => b switch
    {
        DeckBucket.Lands     => q.Lands,
        DeckBucket.Ramp      => q.Ramp,
        DeckBucket.Draw      => q.Draw,
        DeckBucket.Removal   => q.Removal,
        DeckBucket.Creatures => q.Creatures,
        _                    => q.Other,
    };
}
