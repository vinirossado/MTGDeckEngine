using MtgDeckEngine.Core.Models;
using Xunit;

namespace MtgDeckEngine.UnitTests;

public class ComboAttributionTests
{
    private static ComboVariant Combo(params string[] pieces)
        => new(pieces, ["Infinite mill"], ["Repeat."], null);

    private static readonly string[] Deck = ["Kheru Goldkeeper", "Gravecrawler", "Sol Ring"];

    private static IReadOnlyList<ComboUnlock> Attribute(
        ComboVariant[] assembled, ComboVariant[] almost, params string[] owned)
        => ComboAttribution.Attribute(assembled, almost, owned, Deck);

    [Fact]
    public void Nothing_in_nothing_out()
        => Assert.Empty(Attribute([], [], "Altar of Dementia"));

    [Fact]
    public void A_combo_your_card_completes_is_credited_to_it()
    {
        // The case this exists for: two pieces already in the deck, the third
        // in your box.
        var u = Attribute(
            [Combo("Kheru Goldkeeper", "Gravecrawler", "Altar of Dementia")], [],
            "Altar of Dementia");

        Assert.Equal("Altar of Dementia", u.Single().CardName);
        Assert.Equal(["Altar of Dementia"], u.Single().Completes.Single().OwnedPieces);
    }

    [Fact]
    public void A_combo_the_deck_already_assembled_is_not_an_unlock()
        // It uses none of your cards, so it was there before you opened the box.
        => Assert.Empty(Attribute([Combo("Kheru Goldkeeper", "Gravecrawler")], [], "Altar of Dementia"));

    [Fact]
    public void A_combo_needing_two_of_your_cards_is_credited_to_both()
    {
        var u = Attribute([Combo("Sol Ring", "Intruder Alarm", "Cryptolith Rite")], [],
            "Intruder Alarm", "Cryptolith Rite");

        Assert.Equal(2, u.Count);
        Assert.All(u, x => Assert.Equal(
            ["Cryptolith Rite", "Intruder Alarm"],
            x.Completes.Single().OwnedPieces.OrderBy(p => p).ToList()));
    }

    [Fact]
    public void One_card_away_counts_only_a_gap_of_exactly_one()
    {
        // A combo three cards away is a different deck, not a near miss — and
        // the source promises nothing about the size of the gap, so it is
        // counted here rather than trusted.
        var u = Attribute([],
            [
                Combo("Altar of Dementia", "Sol Ring", "Naru Meha"),              // 1 missing
                Combo("Altar of Dementia", "Thing One", "Thing Two", "Thing Three"), // 3 missing
            ],
            "Altar of Dementia");

        Assert.Equal(1, u.Single().OneCardAway);
    }

    [Fact]
    public void A_card_you_own_does_not_count_as_missing()
        // Both owned cards are in hand, so this combo is one card away, not two.
        => Assert.Equal(1, Attribute([],
            [Combo("Intruder Alarm", "Cryptolith Rite", "Naru Meha")],
            "Intruder Alarm", "Cryptolith Rite").First().OneCardAway);

    [Fact]
    public void A_piece_the_caller_counts_as_held_is_not_missing()
    {
        // The commander is the case: it is handed to Spellbook separately from
        // the deck, so a caller that forgets to add it back reports every line
        // running through it as one short of a card that is always available.
        var almost = new[] { Combo("Altar of Dementia", "Teval, the Balanced Scale", "Naru Meha") };

        // Without the commander in the held set, two pieces read as missing and
        // the line is not a near miss at all — it vanishes from the report.
        Assert.Empty(ComboAttribution.Attribute([], almost, ["Altar of Dementia"], Deck));

        // With it, exactly one is missing and the line is one card away.
        Assert.Equal(1, ComboAttribution
            .Attribute([], almost, ["Altar of Dementia"], [.. Deck, "Teval, the Balanced Scale"])
            .Single().OneCardAway);
    }

    [Fact]
    public void A_card_that_unlocks_nothing_is_left_out()
        // Reporting a zero for every card you own buries the ones that matter.
        => Assert.DoesNotContain(
            Attribute([Combo("Kheru Goldkeeper", "Gravecrawler", "Altar of Dementia")], [],
                "Altar of Dementia", "Roil Elemental"),
            u => u.CardName == "Roil Elemental");

    [Fact]
    public void Completed_combos_outrank_near_misses_however_many()
    {
        // The ordering rule: one line you can actually assemble beats fifty you
        // cannot. Altar completes one; Intruder Alarm is close to many.
        var almost = Enumerable.Range(0, 50)
            .Select(i => Combo("Intruder Alarm", "Sol Ring", $"Missing {i}")).ToArray();

        var u = Attribute(
            [Combo("Kheru Goldkeeper", "Gravecrawler", "Altar of Dementia")], almost,
            "Intruder Alarm", "Altar of Dementia");

        Assert.Equal("Altar of Dementia", u[0].CardName);
        Assert.Equal(50, u[1].OneCardAway);
    }

    [Fact]
    public void Among_cards_completing_nothing_the_closer_one_leads()
    {
        // The real pair: Intruder Alarm is one card from 49 lines and
        // Cryptolith Rite from 2, and neither finishes anything on its own.
        var almost = Enumerable.Range(0, 49).Select(i => Combo("Intruder Alarm", $"M{i}"))
            .Concat(Enumerable.Range(0, 2).Select(i => Combo("Cryptolith Rite", $"N{i}")))
            .ToArray();

        var u = Attribute([], almost, "Cryptolith Rite", "Intruder Alarm");

        Assert.Equal(["Intruder Alarm", "Cryptolith Rite"], u.Select(x => x.CardName).ToList());
    }

    [Fact]
    public void Cards_level_on_both_counts_order_by_name()
        // Something has to decide, and it must be a property of the cards:
        // ordering by the caller's input makes two runs of one request disagree.
        => Assert.Equal(
            ["Altar of Dementia", "Zuran Orb"],
            Attribute(
                [Combo("Sol Ring", "Altar of Dementia"), Combo("Sol Ring", "Zuran Orb")], [],
                "Zuran Orb", "Altar of Dementia")
                .Select(x => x.CardName).ToList());

    [Fact]
    public void Matching_ignores_case_on_both_sides()
        => Assert.Single(Attribute(
            [Combo("kheru goldkeeper", "GRAVECRAWLER", "altar of dementia")], [],
            "Altar of Dementia"));
}

public class SpellbookPrerequisiteTests
{
    private static string? Of(string? raw)
        => new MtgDeckEngine.Ingestion.Dto.SpellbookVariant { NotablePrerequisites = raw }
            .PrerequisitesOrNull;

    [Theory]
    [InlineData("None")]
    [InlineData("none")]
    [InlineData("NONE")]
    [InlineData("  None  ")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Nothing_to_require_reads_as_null(string? raw)
        // Spellbook writes "None" rather than leaving the field empty, and
        // rendering that to a reader states a requirement the combo has not got.
        => Assert.Null(Of(raw));

    [Theory]
    [InlineData("All permanents are untapped.", "All permanents are untapped.")]
    [InlineData("  You control a Zombie.  ", "You control a Zombie.")]
    [InlineData("None of your creatures are tapped.", "None of your creatures are tapped.")]
    public void A_real_prerequisite_survives(string raw, string expected)
        // The last one is the boundary: it starts with the sentinel word and is
        // a requirement, so matching on a prefix rather than the whole value
        // would silently drop it.
        => Assert.Equal(expected, Of(raw));
}
