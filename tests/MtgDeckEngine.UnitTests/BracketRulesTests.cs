using MtgDeckEngine.Core.Brackets;
using Xunit;

namespace MtgDeckEngine.UnitTests;

/// <summary>
/// Covers WotC's bracket rules as revised 14 December 2026. Every numeric limit
/// is tested at its boundary pair — the last value that stays in a bracket and
/// the first that leaves it — because the limits are all comparisons and a
/// single representative per range cannot tell &lt; from &lt;=.
/// </summary>
public class BracketRulesTests
{
    private static BracketRules.Signals S(
        int gc = 0, bool mld = false, int combos = 0, bool banned = false,
        int fastMana = 0, int extraTurns = 0)
        => new(
            GameChangerCount: gc,
            HasMassLandDenial: mld,
            HasExtraTurns: extraTurns > 0,
            TwoCardCombos: combos,
            HasBannedCards: banned,
            FastManaGameChangerCount: fastMana,
            ExtraTurnCount: extraTurns);

    [Theory]
    [InlineData(0, 2)]   // nothing flagged — the floor
    [InlineData(1, 3)]   // first Game Changer leaves Battlecruiser
    [InlineData(3, 3)]   // last value Bracket 3 allows
    [InlineData(4, 4)]   // first value it does not
    [InlineData(6, 4)]   // last value Bracket 4 allows
    [InlineData(7, 5)]   // first value it does not — and 5 is now reachable
    [InlineData(59, 5)]  // the whole list
    public void Game_changer_count_sets_the_bracket(int gc, int expected)
        => Assert.Equal(expected, BracketRules.Evaluate(S(gc: gc)).Level);

    [Theory]
    [InlineData(0, 3)]   // three Game Changers, none fast mana — Bracket 3
    [InlineData(1, 4)]   // Bracket 3 allows no fast mana at all
    [InlineData(3, 4)]   // last value Bracket 4 allows
    public void Fast_mana_game_changers_are_capped_separately(int fastMana, int expected)
        => Assert.Equal(expected, BracketRules.Evaluate(S(gc: 3, fastMana: fastMana)).Level);

    [Fact]
    public void A_fourth_fast_mana_game_changer_forces_bracket_five()
    {
        // Four fast mana inside the six-Game-Changer allowance: the total is
        // legal at Bracket 4 and the category is not, which is exactly the case
        // a total-only count gets wrong.
        var (level, label) = BracketRules.Evaluate(S(gc: 6, fastMana: 4));

        Assert.Equal(5, level);
        Assert.Equal("Unlimited", label);
    }

    [Fact]
    public void Mass_land_denial_forces_bracket_five()
    {
        // It used to force 4. Bracket 4 now forbids it outright, so the only
        // bracket left is 5.
        Assert.Equal(5, BracketRules.Evaluate(S(mld: true)).Level);
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 4)]   // Bracket 3 permits no two-card combo at any speed
    [InlineData(5, 4)]
    public void Two_card_combos_force_bracket_four(int combos, int expected)
        => Assert.Equal(expected, BracketRules.Evaluate(S(combos: combos)).Level);

    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 3)]   // one flat extra-turn effect is the allowance
    [InlineData(2, 4)]   // more than one reads as planning to chain them
    public void Extra_turn_effects_are_capped_at_one(int extraTurns, int expected)
        => Assert.Equal(expected, BracketRules.Evaluate(S(extraTurns: extraTurns)).Level);

    [Fact]
    public void Banned_cards_are_not_a_bracket()
    {
        var (level, label) = BracketRules.Evaluate(S(banned: true, gc: 9));

        Assert.Equal(0, level);
        Assert.Contains("Illegal", label);
    }

    [Fact]
    public void Bracket_one_is_still_not_claimed()
    {
        // Exhibition and Battlecruiser forbid the same cards and differ by
        // theme, so no list can establish 1.
        Assert.Equal(BracketRules.Floor, BracketRules.Evaluate(S()).Level);
        Assert.Equal(2, BracketRules.Floor);
    }

    [Fact]
    public void Bracket_five_is_derivable_now()
    {
        // The inverse of the assertion this file used to make. Before December
        // 2026 brackets 4 and 5 shared their card rules and 5 was unreachable;
        // Bracket 4 now has limits of its own, and exceeding them leaves only 5.
        Assert.Equal(5, BracketRules.MaxDerivable);
        Assert.Equal(5, BracketRules.Evaluate(S(mld: true)).Level);
    }

    [Theory]
    [InlineData(1, "Exhibition")]
    [InlineData(2, "Battlecruiser")]
    [InlineData(3, "Clash")]
    [InlineData(4, "High-Power")]
    [InlineData(5, "Unlimited")]
    public void Labels_are_the_current_names(int level, string expected)
        => Assert.Equal(expected, BracketRules.Label(level));

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void Labels_outside_the_scale_are_empty(int level)
        => Assert.Equal("", BracketRules.Label(level));

    [Fact]
    public void An_uncategorising_caller_lands_below_the_truth_not_above()
    {
        // FastManaGameChangerCount defaults to 0 for callers that cannot
        // categorise. The property that matters is the direction of the error:
        // such a caller must under-report the bracket, never over-report it.
        var categorised = BracketRules.Evaluate(S(gc: 6, fastMana: 6)).Level;
        var blind = BracketRules.Evaluate(S(gc: 6)).Level;

        Assert.True(blind <= categorised);
    }
}
