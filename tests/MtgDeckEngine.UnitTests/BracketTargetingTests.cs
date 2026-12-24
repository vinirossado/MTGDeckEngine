using MtgDeckEngine.Core.Brackets;
using MtgDeckEngine.Core.Models;
using MtgDeckEngine.Graph;
using Xunit;

namespace MtgDeckEngine.UnitTests;

/// <summary>
/// Building towards a bracket rather than merely under it.
///
/// The measurement that produced this: four commanders at EUR 300 to EUR 2000,
/// and three never moved off Bracket 2 or 3 — the Ur-Sphinx held eleven Game
/// Changers in its pool and took one at every budget. Budget was never the
/// binding constraint; the scorer was, because it ranks on function overlap and
/// curve and a Game Changer looks to it like any other card in its role.
/// </summary>
public class BracketTargetingTests
{
    // Real names, because the categories are keyed by name and an invented card
    // is neither a Game Changer nor fast mana.
    private const string FastMana = "Grim Monolith";
    private const string Tutor = "Demonic Tutor";
    private const string Disruption = "Cyclonic Rift";
    private const string Resource = "Rhystic Study";

    private static CardRecommendation Card(
        string name, decimal price = 1m, string typeLine = "Sorcery",
        string? oracle = null, decimal inclusion = 10m, bool gc = false)
        => new(OracleId: name, Name: name, Category: null,
               InclusionPct: inclusion, SynergyScore: null, PriceEur: price,
               TypeLine: typeLine, IsGameChanger: gc, OracleText: oracle);

    /// <summary>A filler the swap may take: same role as the candidates, worthless.</summary>
    private static CardRecommendation Filler(int i, decimal price = 0.1m)
        => Card($"filler-{i}", price);

    private static List<CardRecommendation> Deck(int fillers = 20)
        => Enumerable.Range(0, fillers).Select(i => Filler(i)).ToList();

    private static (int Placed, int InDeck, decimal Spent) Run(
        List<CardRecommendation> chosen,
        List<CardRecommendation> pool,
        BracketConstraint constraint,
        decimal budget = 1000m)
    {
        var inDeck = chosen.Select(c => c.OracleId).ToHashSet(StringComparer.Ordinal);
        var score = chosen.Concat(pool).ToDictionary(c => c.OracleId, _ => 0.0);
        var running = chosen.Sum(c => c.PriceEur ?? 0m);

        var placed = BracketTargeting.AddGameChangers(
            chosen, inDeck, pool, score, budget, constraint, ref running);

        return (placed.Count,
                chosen.Count(c => GameChangers.IsGameChanger(c.Name) || c.IsGameChanger),
                running);
    }

    // ---- brackets that want no Game Changers at all ----

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_bracket_that_allows_no_game_changers_adds_none(int bracket)
    {
        var result = Run(Deck(), [Card(Tutor, 40m), Card(Disruption, 25m)],
            BracketConstraint.For(bracket));

        Assert.Equal(0, result.Placed);
    }

    [Fact]
    public void An_unconstrained_bracket_adds_none()
    {
        // Bracket 5 has no limit to aim at. Filling towards int.MaxValue would
        // replace the whole deck with Game Changers, which is not what asking
        // for "no restrictions" means.
        var result = Run(Deck(), [Card(Tutor, 40m), Card(Disruption, 25m)],
            BracketConstraint.For(5));

        Assert.Equal(0, result.Placed);
    }

    // ---- the limits each bracket aims at ----

    [Fact]
    public void Bracket_three_fills_to_its_three_and_stops()
    {
        var pool = Enumerable.Range(0, 6)
            .Select(i => Card(GameChangers.AllNames.ElementAt(i), 5m, inclusion: 50 - i))
            .ToList();

        var result = Run(Deck(), pool, BracketConstraint.For(3));

        Assert.Equal(BracketRules.Bracket3MaxGameChangers, result.Placed);
    }

    [Fact]
    public void Bracket_four_fills_to_its_six_and_stops()
    {
        var pool = Enumerable.Range(0, 10)
            .Select(i => Card(GameChangers.AllNames.ElementAt(i), 5m, inclusion: 50 - i))
            .ToList();

        var result = Run(Deck(30), pool, BracketConstraint.For(4));

        Assert.Equal(BracketRules.Bracket4MaxGameChangers, result.Placed);
    }

    [Fact]
    public void Bracket_three_takes_no_fast_mana_game_changer()
    {
        // Its sub-limit is zero, and one fast-mana Game Changer alone lifts a
        // deck to Bracket 4 — so taking one would overshoot the very target.
        var chosen = Deck();
        var result = Run(chosen, [Card(FastMana, 5m, inclusion: 99m)], BracketConstraint.For(3));

        Assert.Equal(0, result.Placed);
        Assert.DoesNotContain(chosen, c => c.Name == FastMana);
    }

    [Fact]
    public void Bracket_four_takes_at_most_three_fast_mana_game_changers()
    {
        var fast = GameChangers.AllNames
            .Where(GameChangers.IsPermanentFastMana)
            .Take(6)
            .Select((n, i) => Card(n, 5m, inclusion: 99 - i))
            .ToList();

        var chosen = Deck(30);
        Run(chosen, fast, BracketConstraint.For(4));

        Assert.Equal(
            BracketRules.Bracket4MaxFastManaGameChangers,
            chosen.Count(c => GameChangers.IsPermanentFastMana(c.Name)));
    }

    [Fact]
    public void Fast_mana_filling_up_does_not_block_the_rest_of_the_six()
    {
        // The sub-limit caps one category, not the pass: after three fast-mana
        // cards it must keep going with the others.
        var pool = GameChangers.AllNames.Where(GameChangers.IsPermanentFastMana).Take(5)
            .Concat(GameChangers.AllNames.Where(n => !GameChangers.IsPermanentFastMana(n)).Take(5))
            .Select((n, i) => Card(n, 5m, inclusion: 99 - i))
            .ToList();

        var result = Run(Deck(30), pool, BracketConstraint.For(4));

        Assert.Equal(BracketRules.Bracket4MaxGameChangers, result.Placed);
    }

    // ---- the budget ----

    [Theory]
    // The boundary: the deck starts at 2.0 (20 fillers at 0.10). Swapping in a
    // card costs its price less the 0.10 refund, so a 10.00 card lands the total
    // at 11.90 — affordable at 11.90, not at 11.89.
    [InlineData(11.90, 1)]
    [InlineData(11.89, 0)]
    public void The_last_affordable_swap_happens_and_the_first_unaffordable_does_not(
        double budget, int expected)
    {
        var result = Run(Deck(), [Card(Tutor, 10m)], BracketConstraint.For(4), (decimal)budget);

        Assert.Equal(expected, result.Placed);
    }

    [Fact]
    public void A_card_it_cannot_afford_does_not_stop_a_cheaper_one_behind_it()
    {
        // Most-played first, so an expensive card can sit ahead of an affordable
        // one. Skipping is not stopping.
        var result = Run(Deck(),
            [Card(Tutor, 900m, inclusion: 99m), Card(Disruption, 5m, inclusion: 10m)],
            BracketConstraint.For(4), budget: 50m);

        Assert.Equal(1, result.Placed);
    }

    // ---- what the swap may take ----

    [Fact]
    public void It_never_takes_a_land()
    {
        // The quotas size the manabase; a Game Changer displacing a land leaves
        // the deck a land short with nothing to notice it.
        var chosen = new List<CardRecommendation>
        {
            Card("Island", 0.1m, "Basic Land — Island"),
            Card("Forest", 0.1m, "Basic Land — Forest"),
        };

        var result = Run(chosen, [Card(Tutor, 5m)], BracketConstraint.For(4));

        Assert.Equal(0, result.Placed);
        Assert.Equal(2, chosen.Count(c => c.TypeLine!.Contains("Land")));
    }

    [Fact]
    public void It_never_takes_another_game_changer()
    {
        // Trading one for another spends a card and moves the bracket nowhere.
        var chosen = Deck(5);
        chosen.Add(Card(Resource, 30m));

        var result = Run(chosen, [Card(Tutor, 5m)], BracketConstraint.For(4));

        Assert.Contains(chosen, c => c.Name == Resource);
        Assert.Equal(1, result.Placed);
    }

    [Fact]
    public void A_candidate_with_no_card_in_its_role_is_skipped()
    {
        // A creature Game Changer against a deck of sorceries: no same-role
        // victim, so the swap would have to break a quota.
        var chosen = new List<CardRecommendation> { Card("only-a-land", 0.1m, "Land") };

        Assert.Equal(0, Run(chosen, [Card(Tutor, 5m)], BracketConstraint.For(4)).Placed);
    }

    // ---- bookkeeping ----

    [Fact]
    public void It_keeps_the_deck_the_same_size()
    {
        var chosen = Deck(30);
        var before = chosen.Count;

        Run(chosen, Enumerable.Range(0, 10)
            .Select(i => Card(GameChangers.AllNames.ElementAt(i), 5m, inclusion: 50 - i)).ToList(),
            BracketConstraint.For(4));

        Assert.Equal(before, chosen.Count);
    }

    [Fact]
    public void It_reports_the_cards_it_placed_so_they_can_be_protected()
    {
        // The return value is load-bearing: the upgrade pass that runs next
        // cannot see why these cards are here, and without the list it trades
        // them straight back out.
        var chosen = Deck();
        var inDeck = chosen.Select(c => c.OracleId).ToHashSet(StringComparer.Ordinal);
        var pool = new List<CardRecommendation> { Card(Tutor, 5m), Card(Disruption, 5m) };
        var score = chosen.Concat(pool).ToDictionary(c => c.OracleId, _ => 0.0);
        var running = 2m;

        var placed = BracketTargeting.AddGameChangers(
            chosen, inDeck, pool, score, 1000m, BracketConstraint.For(4), ref running);

        Assert.Equal([Disruption, Tutor], placed.Order());
        Assert.All(placed, id => Assert.Contains(chosen, c => c.OracleId == id));
    }

    [Fact]
    public void It_charges_the_running_total_for_what_it_spent()
    {
        var result = Run(Deck(), [Card(Tutor, 10m)], BracketConstraint.For(4));

        // 20 fillers at 0.10 is 2.00; one of them leaves and a 10.00 card arrives.
        Assert.Equal(11.90m, result.Spent);
    }

    [Fact]
    public void It_prefers_the_most_played_game_changer_over_the_cheapest()
    {
        // Inclusion is the only signal saying a Game Changer is wanted in *this*
        // commander's decks; the score map cannot say it, which is the whole
        // reason this pass exists.
        var chosen = Deck();
        Run(chosen,
            [Card(Tutor, 50m, inclusion: 90m), Card(Disruption, 1m, inclusion: 5m)],
            BracketConstraint.For(4), budget: 55m);

        Assert.Contains(chosen, c => c.Name == Tutor);
    }

    // ---- the pass that runs next, and nearly undid all of it ----

    [Fact]
    public void A_protected_card_survives_the_upgrade_pass()
    {
        // The defect this exists for: targeting placed ten Game Changers and the
        // upgrade pass traded every one of them away, because it ranks by score
        // and the score cannot see what a Game Changer is. The deck came back
        // with none and the bracket never moved.
        var tutor = Card(Tutor, 5m);
        var chosen = new List<CardRecommendation> { tutor, Filler(1) };
        var inDeck = chosen.Select(c => c.OracleId).ToHashSet(StringComparer.Ordinal);
        var better = Card("something-the-scorer-loves", 5m);
        var pool = new List<CardRecommendation> { better };

        var score = new Dictionary<string, double>
        {
            [tutor.OracleId] = 0.0,
            [chosen[1].OracleId] = 0.0,
            [better.OracleId] = 99.0,
        };
        var running = chosen.Sum(c => c.PriceEur ?? 0m);

        DeckPacking.UpgradeWithinBudget(
            chosen, inDeck, lands: [], nonlands: pool, score, budget: 1000m,
            constraint: BracketConstraint.For(4), running: ref running,
            protectedOracleIds: new HashSet<string>(StringComparer.Ordinal) { tutor.OracleId });

        Assert.Contains(chosen, c => c.OracleId == tutor.OracleId);
    }

    [Fact]
    public void Without_protection_the_upgrade_pass_trades_it_away()
    {
        // The other half of the pair: the guard is load-bearing, not defensive.
        // Same inputs, no protected set, and the Game Changer is gone.
        var tutor = Card(Tutor, 5m);
        var chosen = new List<CardRecommendation> { tutor, Filler(1) };
        var inDeck = chosen.Select(c => c.OracleId).ToHashSet(StringComparer.Ordinal);
        var better = Card("something-the-scorer-loves", 5m);

        var score = new Dictionary<string, double>
        {
            [tutor.OracleId] = 0.0,
            [chosen[1].OracleId] = 0.0,
            [better.OracleId] = 99.0,
        };
        var running = chosen.Sum(c => c.PriceEur ?? 0m);

        DeckPacking.UpgradeWithinBudget(
            chosen, inDeck, lands: [], nonlands: [better], score, budget: 1000m,
            constraint: BracketConstraint.For(4), running: ref running);

        Assert.DoesNotContain(chosen, c => c.OracleId == tutor.OracleId);
    }
}
