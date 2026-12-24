using MtgDeckEngine.Core.Models;
using Xunit;

namespace MtgDeckEngine.UnitTests;

public class SlotAssignmentTests
{
    private static SlotBid Bid(string card, params (string Slot, double Score)[] options)
        => new(card, options.Select(o => new SlotOption(o.Slot, o.Score, ["because"])).ToList());

    private static string? TakenBy(IReadOnlyList<SlotAward> awards, string card)
        => awards.Single(a => a.CardName == card).Taken?.SlotCardName;

    [Fact]
    public void No_bids_awards_nothing()
        => Assert.Empty(SlotAssignment.Assign([]));

    [Fact]
    public void A_card_with_no_slot_it_could_take_gets_none()
        => Assert.Null(TakenBy(SlotAssignment.Assign([Bid("Mox Amber")]), "Mox Amber"));

    [Fact]
    public void A_single_card_takes_its_best_slot()
        => Assert.Equal(
            "Worn Powerstone",
            TakenBy(
                SlotAssignment.Assign([Bid("Sol Ring", ("Worn Powerstone", 9), ("Llanowar Elves", 4))]),
                "Sol Ring"));

    [Fact]
    public void The_stronger_claim_takes_the_contested_slot()
    {
        // Both want Worn Powerstone's slot. Sol Ring covers it better, so the
        // other falls to its own second choice rather than to nothing.
        var awards = SlotAssignment.Assign([
            Bid("Mind Stone", ("Worn Powerstone", 7), ("Llanowar Elves", 3)),
            Bid("Sol Ring",   ("Worn Powerstone", 9), ("Llanowar Elves", 5)),
        ]);

        Assert.Equal("Worn Powerstone", TakenBy(awards, "Sol Ring"));
        Assert.Equal("Llanowar Elves", TakenBy(awards, "Mind Stone"));
    }

    [Fact]
    public void A_loser_with_nowhere_else_to_go_gets_none()
        => Assert.Null(TakenBy(
            SlotAssignment.Assign([
                Bid("Mind Stone", ("Worn Powerstone", 7)),
                Bid("Sol Ring",   ("Worn Powerstone", 9)),
            ]),
            "Mind Stone"));

    [Fact]
    public void Input_order_does_not_change_the_answer()
    {
        var a = Bid("Mind Stone", ("Worn Powerstone", 7), ("Llanowar Elves", 3));
        var b = Bid("Sol Ring", ("Worn Powerstone", 9), ("Llanowar Elves", 5));

        var forward = SlotAssignment.Assign([a, b]);
        var reversed = SlotAssignment.Assign([b, a]);

        Assert.Equal(TakenBy(forward, "Sol Ring"), TakenBy(reversed, "Sol Ring"));
        Assert.Equal(TakenBy(forward, "Mind Stone"), TakenBy(reversed, "Mind Stone"));
    }

    [Fact]
    public void Equal_claims_break_by_name_not_by_order()
    {
        // Same score on the same slot. Something has to decide, and it must be
        // a property of the cards — otherwise two runs of the same request
        // disagree about which card the pilot should sleeve.
        var awards = SlotAssignment.Assign([
            Bid("Zuran Orb", ("Worn Powerstone", 7)),
            Bid("Arcane Signet", ("Worn Powerstone", 7)),
        ]);

        Assert.Equal("Worn Powerstone", TakenBy(awards, "Arcane Signet"));
        Assert.Null(TakenBy(awards, "Zuran Orb"));
    }

    [Fact]
    public void Every_card_that_bids_is_answered_for()
    {
        var awards = SlotAssignment.Assign([
            Bid("Mind Stone", ("Worn Powerstone", 7)),
            Bid("Sol Ring", ("Worn Powerstone", 9)),
            Bid("Mox Amber"),
        ]);

        Assert.Equal(
            ["Mind Stone", "Mox Amber", "Sol Ring"],
            awards.Select(a => a.CardName).OrderBy(n => n).ToList());
    }

    [Fact]
    public void A_slot_is_never_awarded_twice()
    {
        var awards = SlotAssignment.Assign([
            Bid("A", ("Slot", 9), ("Other", 1)),
            Bid("B", ("Slot", 8), ("Other", 2)),
            Bid("C", ("Slot", 7), ("Other", 3)),
        ]);

        var slots = awards.Where(a => a.Taken is not null).Select(a => a.Taken!.SlotCardName).ToList();
        Assert.Equal(slots.Count, slots.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }
}
