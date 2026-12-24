using MtgDeckEngine.Core.Interfaces;
using MtgDeckEngine.Core.Models;
using Xunit;

namespace MtgDeckEngine.UnitTests;

public class DeckSlotsTests
{
    private static DeckCardFact Card(string name, string? typeLine)
        => new(name, 1, IsCommander: false, Resolved: true, TypeLine: typeLine);

    [Theory]
    [InlineData("Breeding Pool", "Land — Forest Island", true)]
    [InlineData("Forest", "Basic Land — Forest", true)]
    [InlineData("Dryad Arbor", "Land Creature — Forest Dryad", true)]
    [InlineData("Lion's Eye Diamond", "Artifact", false)]
    [InlineData("Sol Ring", "Artifact", false)]
    [InlineData("Landfall Scout", "Creature — Human Scout", false)]
    public void A_card_is_a_land_when_its_type_line_says_so(string n, string t, bool expected)
        => Assert.Equal(expected, DeckSlots.IsLand(Card(n, t)));

    [Fact]
    public void A_card_with_no_type_line_is_not_a_land()
        // Unresolved lines carry no type. Guessing "land" would let one cut a
        // real land; guessing "spell" only costs it a slot it may not deserve.
        => Assert.False(DeckSlots.IsLand(Card("Mystery", null)));

    [Fact]
    public void A_card_with_no_type_line_is_not_a_basic_land()
        => Assert.False(DeckSlots.IsBasicLand(Card("Mystery", null)));

    [Theory]
    [InlineData("Basic Land — Island", true)]
    [InlineData("Land — Island", false)]
    [InlineData("Snow Basic Land — Island", true)]
    public void Basic_is_narrower_than_land(string typeLine, bool expected)
        => Assert.Equal(expected, DeckSlots.IsBasicLand(Card("x", typeLine)));

    [Fact]
    public void A_land_may_take_a_lands_slot()
        => Assert.True(DeckSlots.SameKind(
            Card("Misty Rainforest", "Land"), Card("Breeding Pool", "Land — Forest Island")));

    [Fact]
    public void A_spell_may_take_a_spells_slot()
        => Assert.True(DeckSlots.SameKind(Card("Sol Ring", "Artifact"), Card("Mind Stone", "Artifact")));

    [Fact]
    public void A_spell_may_not_take_a_lands_slot()
        // The exact pair that produced the rule: both read as "produces one
        // mana, free to deploy", and taking the swap cuts a land.
        => Assert.False(DeckSlots.SameKind(
            Card("Lion's Eye Diamond", "Artifact"), Card("Breeding Pool", "Land — Forest Island")));

    [Fact]
    public void A_land_may_not_take_a_spells_slot()
        => Assert.False(DeckSlots.SameKind(
            Card("Breeding Pool", "Land — Forest Island"), Card("Lion's Eye Diamond", "Artifact")));
}
