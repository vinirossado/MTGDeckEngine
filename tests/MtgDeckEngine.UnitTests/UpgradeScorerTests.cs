using MtgDeckEngine.Core.Brackets;
using MtgDeckEngine.Core.Models;
using Xunit;

namespace MtgDeckEngine.UnitTests;

/// <summary>
/// Every case here is a replacement the scorer actually proposed for a real
/// Temur cEDH list and got wrong. The deck was Xyris, the Writhing Storm, whose
/// commander triggers on opponents drawing.
/// </summary>
public class UpgradeScorerTests
{
    private static ScorableCard Card(
        string name, string typeLine, string oracle, decimal? mv, decimal price,
        params string[] colors)
    {
        var role = CardRoleClassifier.Classify(typeLine, oracle);
        var fns = CardFunctions.Classify(typeLine, oracle, mv);
        return new ScorableCard(
            name, role, fns, CardFunctions.ManaOutput(oracle), mv, price,
            colors.Length == 0 ? null : colors.ToHashSet(StringComparer.OrdinalIgnoreCase));
    }

    // ---- the cards, as Scryfall prints them ----

    private static ScorableCard Timetwister() => Card(
        "Timetwister", "Sorcery",
        "Each player shuffles their hand and graveyard into their library, then draws seven cards.",
        3m, 4311.44m, "U");

    private static ScorableCard WheelOfFortune() => Card(
        "Wheel of Fortune", "Sorcery",
        "Each player discards their hand, then draws seven cards.", 3m, 265.45m, "R");

    private static ScorableCard Windfall() => Card(
        "Windfall", "Sorcery",
        "Each player discards their hand, then draws cards equal to the greatest number of cards a player discarded this way.",
        3m, 4.32m, "U");

    private static ScorableCard Divination() => Card(
        "Divination", "Sorcery", "Draw two cards.", 3m, 0.02m, "U");

    private static ScorableCard TropicalIsland() => Card(
        "Tropical Island", "Land — Forest Island", "({T}: Add {G} or {U}.)", 0m, 366.02m, "G", "U");

    private static ScorableCard BreedingPool() => Card(
        "Breeding Pool", "Land — Forest Island",
        "As this land enters, you may pay 2 life. If you don't, it enters tapped.\n({T}: Add {G} or {U}.)",
        0m, 14m, "G", "U");

    private static ScorableCard SwiftwaterCliffs() => Card(
        "Swiftwater Cliffs", "Land",
        "This land enters tapped.\nWhen this land enters, you gain 1 life.\n{T}: Add {U} or {R}.",
        0m, 0.02m, "U", "R");

    // ---- wheels ----

    [Fact]
    public void A_wheel_is_not_plain_card_draw()
    {
        // The whole failure in one assertion: both are "draw" cards and both
        // cost three, so without a wheel label they carried identical functions.
        Assert.True(CardFunctions
            .Classify("Sorcery", "Each player discards their hand, then draws seven cards.", 3m)
            .HasFlag(CardFunction.WheelEffect));

        Assert.False(CardFunctions
            .Classify("Sorcery", "Draw two cards.", 3m)
            .HasFlag(CardFunction.WheelEffect));
    }

    [Theory]
    [InlineData("Each player shuffles their hand and graveyard into their library, then draws seven cards.")]
    [InlineData("Each player discards their hand, then draws seven cards.")]
    [InlineData("Each player discards their hand, then draws cards equal to the greatest number of cards a player discarded this way.")]
    public void The_three_wheel_wordings_all_match(string oracle)
        => Assert.True(CardFunctions.Classify("Sorcery", oracle, 3m).HasFlag(CardFunction.WheelEffect));

    [Fact]
    public void Windfall_beats_Divination_as_a_replacement_for_Wheel_of_Fortune()
    {
        // What the engine offered was Divination at EUR 0.02, because the price
        // term was the only one still discriminating.
        var leaving = WheelOfFortune();
        var profile = UpgradeScorer.Profile([Timetwister().Functions, leaving.Functions]);

        var windfall = UpgradeScorer.Score(Windfall(), leaving, profile, 200m).Score;
        var divination = UpgradeScorer.Score(Divination(), leaving, profile, 200m).Score;

        Assert.True(windfall > divination,
            $"Windfall {windfall:0.00} should beat Divination {divination:0.00}");
    }

    [Fact]
    public void Windfall_beats_Divination_for_Timetwister_too()
    {
        var leaving = Timetwister();
        var profile = UpgradeScorer.Profile([leaving.Functions, WheelOfFortune().Functions]);

        Assert.True(
            UpgradeScorer.Score(Windfall(), leaving, profile, 200m).Score >
            UpgradeScorer.Score(Divination(), leaving, profile, 200m).Score);
    }

    // ---- lands ----

    [Fact]
    public void A_land_of_the_wrong_colours_does_not_win_on_price()
    {
        // Swiftwater Cliffs is {U}{R} and costs EUR 0.02; Breeding Pool is the
        // {G}{U} the deck actually needs and costs EUR 14. The engine picked the
        // tapland of the wrong colours.
        var leaving = TropicalIsland();
        var profile = UpgradeScorer.Profile([leaving.Functions]);

        var pool = UpgradeScorer.Score(BreedingPool(), leaving, profile, 200m).Score;
        var cliffs = UpgradeScorer.Score(SwiftwaterCliffs(), leaving, profile, 200m).Score;

        Assert.True(pool > cliffs,
            $"Breeding Pool {pool:0.00} should beat Swiftwater Cliffs {cliffs:0.00}");
    }

    [Fact]
    public void Half_the_colours_scores_below_all_of_them()
    {
        var leaving = TropicalIsland();                       // {G}{U}
        var profile = UpgradeScorer.Profile([leaving.Functions]);
        var halfRight = Card("Yavimaya Coast", "Land", "{T}: Add {G} or {U}.", 0m, 5m, "G");

        Assert.True(
            UpgradeScorer.Score(BreedingPool(), leaving, profile, 200m).Score >
            UpgradeScorer.Score(halfRight, leaving, profile, 200m).Score);
    }

    [Theory]
    // unconditional — the penalty applies
    [InlineData("This land enters tapped.\n{T}: Add {U} or {R}.", true)]
    [InlineData("This creature enters the battlefield tapped.", true)]
    // conditional — it does not. Shock, check and fast lands all contain the
    // phrase and none of them deserve the penalty.
    [InlineData("As this land enters, you may pay 2 life. If you don't, it enters tapped.", false)]
    [InlineData("This land enters tapped unless you control a Mountain.", false)]
    [InlineData("This land enters tapped unless you control two or fewer other lands.", false)]
    public void Only_an_unconditional_tapland_is_flagged(string oracle, bool expected)
        => Assert.Equal(expected,
            CardFunctions.Classify("Land", oracle, 0m).HasFlag(CardFunction.EntersTapped));

    [Fact]
    public void Entering_tapped_costs_a_land_that_replaces_an_untapped_one()
    {
        var leaving = TropicalIsland();
        var profile = UpgradeScorer.Profile([leaving.Functions]);
        var untapped = Card("Untapped Dual", "Land", "{T}: Add {G} or {U}.", 0m, 14m, "G", "U");
        var tapped = Card("Tapped Dual", "Land",
            "This land enters tapped.\n{T}: Add {G} or {U}.", 0m, 14m, "G", "U");

        Assert.True(
            UpgradeScorer.Score(untapped, leaving, profile, 200m).Score >
            UpgradeScorer.Score(tapped, leaving, profile, 200m).Score);
    }

    [Fact]
    public void Colourless_decks_are_unaffected_by_the_colour_term()
    {
        // The term only applies when the outgoing card produced colours, so an
        // Omarthis-style list scores exactly as it did before.
        var leaving = Card("Thran Dynamo", "Artifact", "{T}: Add {C}{C}{C}.", 4m, 2.25m);
        var candidate = Card("Worn Powerstone", "Artifact",
            "This artifact enters tapped.\n{T}: Add {C}{C}.", 3m, 0.24m);
        var profile = UpgradeScorer.Profile([leaving.Functions]);

        var (score, why) = UpgradeScorer.Score(candidate, leaving, profile, 200m);

        Assert.True(score > 0);
        Assert.DoesNotContain(why, r => r.Contains("colours", StringComparison.Ordinal));
    }
}
