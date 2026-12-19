using MtgDeckEngine.Core.Brackets;
using Xunit;

namespace MtgDeckEngine.UnitTests;

public class BracketEvaluatorTests
{
    [Fact]
    public void Vanilla_budget_list_is_bracket_2()
    {
        var deck = new[] { "Llanowar Elves", "Cultivate", "Forest", "Island", "Mountain" };
        var b = BracketEvaluator.Evaluate(deck);

        Assert.Equal(2, b.Level);
        Assert.Equal("Battlecruiser", b.Label);
        Assert.Equal(0, b.GameChangerCount);
        Assert.False(b.HasMassLandDenial);
        Assert.True(b.IsEstimate);
    }

    [Fact]
    public void A_single_game_changer_forces_at_least_bracket_3()
    {
        var deck = new[] { "Rhystic Study", "Llanowar Elves", "Forest" };
        var b = BracketEvaluator.Evaluate(deck);

        Assert.True(b.Level >= 3);
        Assert.Equal(1, b.GameChangerCount);
        Assert.Contains("Rhystic Study", b.GameChangersFound);
    }

    [Fact]
    public void More_than_three_game_changers_forces_at_least_bracket_4()
    {
        var deck = new[] { "Rhystic Study", "Cyclonic Rift", "Mana Vault", "Demonic Tutor", "The One Ring" };
        var b = BracketEvaluator.Evaluate(deck);

        Assert.True(b.Level >= 4);
        Assert.Equal(5, b.GameChangerCount);
    }

    [Fact]
    public void Fast_mana_game_changers_are_recognised_by_category()
    {
        // Three Game Changers is inside the Bracket 3 allowance, but Mana Vault
        // is Permanent Fast Mana and Bracket 3 allows none — so the categories,
        // not the count, are what move this list.
        var deck = new[] { "Rhystic Study", "Demonic Tutor", "Mana Vault" };
        var b = BracketEvaluator.Evaluate(deck);

        Assert.Equal(3, b.GameChangerCount);
        Assert.Equal(4, b.Level);
        Assert.Contains(b.Reasons, r => r.Contains("Permanent Fast Mana", StringComparison.Ordinal));
    }

    [Fact]
    public void Mass_land_denial_forces_bracket_five()
    {
        // Bracket 4 forbids mass land denial since the December 2026 revision,
        // so the only bracket above it is 5.
        var deck = new[] { "Armageddon", "Llanowar Elves", "Plains" };
        var b = BracketEvaluator.Evaluate(deck);

        Assert.Equal(5, b.Level);
        Assert.True(b.HasMassLandDenial);
    }

    [Fact]
    public void Cards_dropped_from_the_game_changers_list_no_longer_count()
    {
        // Coalition Victory and Panoptic Mirror were removed from the list; the
        // old hand-maintained copy in this project still carried both.
        var deck = new[] { "Coalition Victory", "Panoptic Mirror", "Forest" };
        var b = BracketEvaluator.Evaluate(deck);

        Assert.Equal(0, b.GameChangerCount);
    }

    [Fact]
    public void Cards_added_to_the_game_changers_list_do_count()
    {
        // Added over 2025-2026 and absent from the old copy.
        var deck = new[] { "Mox Opal", "Entomb", "Mana Drain", "Griselbrand" };
        var b = BracketEvaluator.Evaluate(deck);

        Assert.Equal(4, b.GameChangerCount);
    }

    [Fact]
    public void Matches_are_case_insensitive_and_handle_split_cards()
    {
        var deck = new[] { "rhystic study", "Boom // Bust" };
        var b = BracketEvaluator.Evaluate(deck);

        Assert.Equal(1, b.GameChangerCount);   // rhystic study
        Assert.True(b.HasMassLandDenial);      // Boom // Bust
    }
}
