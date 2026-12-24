using MtgDeckEngine.Core.Models;
using Xunit;

namespace MtgDeckEngine.UnitTests;

public class ComboPieceTests
{
    private static ComboVariant Combo(params string[] pieces)
        => new(pieces, ["Infinite mill"], [], null);

    private static readonly string[] Deck =
        ["Kheru Goldkeeper", "Gravecrawler", "Victimize", "Cultivate", "Sol Ring"];

    private static List<string> Pieces(ComboVariant[] assembled, ComboVariant[] almost, params string[] owned)
        => ComboAttribution.DeckPieces(assembled, almost, Deck, owned)
            .Select(p => p.CardName).ToList();

    [Fact]
    public void A_deck_with_no_combos_protects_nothing()
        => Assert.Empty(Pieces([], [], "Altar of Dementia"));

    [Fact]
    public void A_piece_of_an_assembled_combo_is_protected()
        => Assert.Equal(
            ["Gravecrawler", "Kheru Goldkeeper"],
            Pieces([Combo("Kheru Goldkeeper", "Gravecrawler", "Altar of Dementia")], [],
                   "Altar of Dementia").OrderBy(n => n).ToList());

    [Fact]
    public void A_piece_of_a_line_one_card_away_is_protected()
        // The case that produced the rule: Victimize is a piece of a line the
        // Altar itself brings within reach, and the planner offered it as the
        // slot the Altar should take.
        => Assert.Contains("Victimize",
            Pieces([], [Combo("Naru Meha", "Victimize", "Altar of Dementia")], "Altar of Dementia"));

    [Fact]
    public void A_piece_of_a_line_two_cards_away_is_not_protected()
        // The boundary. Protecting every card named by any combo in the
        // catalogue would protect the whole deck and leave nothing to cut.
        => Assert.DoesNotContain("Victimize",
            Pieces([], [Combo("Naru Meha", "Thing", "Victimize", "Altar of Dementia")],
                   "Altar of Dementia"));

    [Fact]
    public void A_card_you_own_is_a_candidate_not_a_slot()
        // Owned cards are what the swap puts in; they are never a slot, so they
        // must not appear here even though they are combo pieces.
        => Assert.DoesNotContain("Altar of Dementia",
            Pieces([Combo("Kheru Goldkeeper", "Gravecrawler", "Altar of Dementia")], [],
                   "Altar of Dementia"));

    [Fact]
    public void A_card_in_no_combo_stays_cuttable()
        => Assert.DoesNotContain("Cultivate",
            Pieces([Combo("Kheru Goldkeeper", "Gravecrawler")], [], "Altar of Dementia"));

    [Fact]
    public void Counts_separate_what_works_from_what_merely_could()
    {
        var p = ComboAttribution.DeckPieces(
            [Combo("Kheru Goldkeeper", "Gravecrawler")],
            [Combo("Kheru Goldkeeper", "Naru Meha", "Altar of Dementia")],
            Deck, ["Altar of Dementia"]);

        var kheru = p.Single(x => x.CardName == "Kheru Goldkeeper");
        Assert.Equal((1, 1), (kheru.InAssembled, kheru.InNearMiss));
    }

    [Fact]
    public void A_piece_of_a_working_line_outranks_one_of_a_possible_line()
        // The order the report is read in: what breaks today before what might
        // not happen tomorrow.
        => Assert.Equal(
            ["Gravecrawler", "Victimize"],
            ComboAttribution.DeckPieces(
                [Combo("Gravecrawler", "Altar of Dementia")],
                [Combo("Naru Meha", "Victimize", "Altar of Dementia")],
                Deck, ["Altar of Dementia"])
            .Select(x => x.CardName).ToList());

    [Fact]
    public void Level_on_assembled_lines_the_one_nearer_more_doors_leads()
        // Gravecrawler and Kheru both sit in the one working line; Gravecrawler
        // is a piece of more lines that are one card away, so it has more to
        // lose and is read first.
        => Assert.Equal(
            ["Gravecrawler", "Kheru Goldkeeper"],
            ComboAttribution.DeckPieces(
                [Combo("Kheru Goldkeeper", "Gravecrawler", "Altar of Dementia")],
                [
                    Combo("Gravecrawler", "Naru Meha", "Altar of Dementia"),
                    Combo("Gravecrawler", "Moritte", "Altar of Dementia"),
                    Combo("Kheru Goldkeeper", "Naru Meha", "Altar of Dementia"),
                ],
                Deck, ["Altar of Dementia"])
            .Select(x => x.CardName).ToList());

    [Fact]
    public void Pieces_level_on_both_counts_order_by_name()
        // Determinism, as everywhere else: ordering by whatever the dictionary
        // yields makes two runs of one request disagree about the same deck.
        => Assert.Equal(
            ["Cultivate", "Victimize"],
            ComboAttribution.DeckPieces(
                [],
                [
                    Combo("Victimize", "Naru Meha", "Moritte"),
                    Combo("Cultivate", "Naru Meha", "Moritte"),
                ],
                Deck, ["Naru Meha"])
            .Select(x => x.CardName).ToList());

    [Fact]
    public void One_card_counted_once_however_many_pieces_name_it()
        => Assert.Single(ComboAttribution.DeckPieces(
            [Combo("Gravecrawler", "Gravecrawler", "Altar of Dementia")], [],
            Deck, ["Altar of Dementia"]));
}
