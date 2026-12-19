using MtgDeckEngine.Core.Interfaces;
using MtgDeckEngine.Core.Models;
using Xunit;

namespace MtgDeckEngine.UnitTests;

/// <summary>
/// The case that earns this: exporting a real Xyris plan produced a 100-line
/// list with Konstrari Annex twice — once for Gaea's Cradle and once for Taiga —
/// because both slots were ranked out of the same pool and both topped on the
/// same card. Commander allows one of any nonbasic card, so the export was not
/// a deck.
/// </summary>
public class SwapSelectionTests
{
    private static SwapCandidate Card(string name)
        => new(name, 1m, "Land", null, null, false, null, 1, 1.0, []);

    private static CardSwap Swap(string leaving, params string[] candidates)
        => new(new DeckCardFact(leaving, 1, false, true), "over the cap",
               candidates.Select(Card).ToList());

    [Fact]
    public void Two_slots_that_top_on_the_same_card_do_not_both_take_it()
    {
        var picks = SwapSelection.PickDistinct(
        [
            Swap("Gaea's Cradle", "Konstrari Annex", "Temple of the False God"),
            Swap("Taiga",         "Konstrari Annex", "Mossfire Valley"),
        ]);

        Assert.Equal(["Konstrari Annex", "Mossfire Valley"], picks.Select(p => p.Replacement));
    }

    [Fact]
    public void The_first_swap_listed_gets_first_choice()
    {
        // Callers pass swaps most-expensive-cut first, so order is the priority:
        // the slot that lost the most takes the better card.
        var picks = SwapSelection.PickDistinct(
        [
            Swap("the expensive cut", "the good one", "the lesser one"),
            Swap("the cheap cut",     "the good one", "the other one"),
        ]);

        Assert.Equal("the good one", picks[0].Replacement);
        Assert.Equal("the other one", picks[1].Replacement);
    }

    [Fact]
    public void A_card_the_deck_already_keeps_is_not_added_a_second_time()
        => Assert.Equal("Mossfire Valley",
            Assert.Single(SwapSelection.PickDistinct(
                [Swap("Taiga", "Konstrari Annex", "Mossfire Valley")],
                alreadyInDeck: ["Konstrari Annex"])).Replacement);

    [Fact]
    public void A_basic_land_in_the_deck_does_not_block_anything_it_should_not()
    {
        // alreadyInDeck carries repeats (8 Islands); the set must not be confused
        // by them, and a basic is never a candidate anyway.
        var picks = SwapSelection.PickDistinct(
            [Swap("Tropical Island", "Lakeside Shack")],
            alreadyInDeck: ["Island", "Island", "Island", "Forest"]);

        Assert.Equal("Lakeside Shack", Assert.Single(picks).Replacement);
    }

    [Fact]
    public void A_slot_whose_every_candidate_is_taken_yields_nothing_rather_than_a_duplicate()
    {
        var picks = SwapSelection.PickDistinct(
        [
            Swap("first",  "only option"),
            Swap("second", "only option"),
        ]);

        Assert.Equal("only option", picks[0].Replacement);
        Assert.Null(picks[1].Replacement);
    }

    [Fact]
    public void A_slot_with_no_candidates_yields_nothing()
        => Assert.Null(Assert.Single(SwapSelection.PickDistinct([Swap("cut with nothing to offer")]))
            .Replacement);

    [Fact]
    public void No_swaps_yields_no_picks()
        => Assert.Empty(SwapSelection.PickDistinct([]));

    [Fact]
    public void The_swap_travels_with_its_pick_so_the_caller_can_say_which_slot_is_empty()
    {
        var picks = SwapSelection.PickDistinct([Swap("Taiga", "Mossfire Valley")]);
        Assert.Equal("Taiga", Assert.Single(picks).Swap.Out.Name);
    }
}
