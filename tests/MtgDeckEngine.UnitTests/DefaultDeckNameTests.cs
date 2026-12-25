using MtgDeckEngine.Core.Brackets;
using MtgDeckEngine.Core.Models;
using MtgDeckEngine.Graph;
using Xunit;

namespace MtgDeckEngine.UnitTests;

/// <summary>
/// The name a build gets when the caller gives none.
///
/// It exists because the reason to save a second deck for one commander is
/// almost always a different budget, and the old default — slug plus a
/// timestamp — put the one thing that differs nowhere in the name.
/// </summary>
public class DefaultDeckNameTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 25, 11, 27, 0, TimeSpan.Zero);

    private static DeckBracket Bracket(int level) => new(
        Level:             level,
        Label:             BracketRules.Label(level),
        GameChangerCount:  0,
        GameChangersFound: [],
        HasMassLandDenial: false,
        HasExtraTurns:     false,
        Reasons:           []);

    private static string Name(
        string? commanderName = "Choco, Seeker of Paradise",
        decimal? budget = 120m,
        DeckBracket? bracket = null)
        => SavedDeckService.DefaultName(commanderName, "choco-seeker-of-paradise", budget, bracket, At);

    [Fact]
    public void It_leads_with_the_commander_and_the_budget()
        => Assert.Equal("Choco, Seeker of Paradise — EUR 120", Name());

    [Fact]
    public void The_bracket_is_appended_when_one_is_known()
        => Assert.Equal("Choco, Seeker of Paradise — EUR 120, B3", Name(bracket: Bracket(3)));

    [Fact]
    public void Two_budgets_give_two_names()
        // The whole point: a second version is told apart by the thing that
        // made it a second version.
        => Assert.NotEqual(Name(budget: 120m), Name(budget: 300m));

    [Fact]
    public void A_build_with_no_budget_falls_back_to_the_timestamp()
        // Nothing else distinguishes one from the next, so the clock does.
        => Assert.Equal("Choco, Seeker of Paradise — 2026-12-25 11:27", Name(budget: null));

    [Fact]
    public void The_slug_stands_in_when_the_display_name_is_unknown()
        => Assert.Equal("choco-seeker-of-paradise — EUR 120", Name(commanderName: null));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void A_blank_display_name_counts_as_unknown(string blank)
        => Assert.StartsWith("choco-seeker-of-paradise", Name(commanderName: blank));

    [Fact]
    public void A_fractional_budget_keeps_its_cents_and_a_round_one_does_not()
        // 120 should not read as "120.00" and 99.5 should not read as "100".
        => Assert.Equal(
            ["Choco, Seeker of Paradise — EUR 120", "Choco, Seeker of Paradise — EUR 99.5"],
            new[] { Name(budget: 120m), Name(budget: 99.5m) });
}
