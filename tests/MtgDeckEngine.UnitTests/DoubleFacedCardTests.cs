using MtgDeckEngine.Ingestion.Dto;
using Xunit;

namespace MtgDeckEngine.UnitTests;

/// <summary>
/// Scryfall puts a double-faced card's picture and rules text on its faces and
/// leaves the top level null. A reader that only looks at the top level sees a
/// card with no art and no text — which is how two cards in a real deck came
/// back imageless, and every double-faced card in the index came back
/// classified on its type line alone.
/// </summary>
public class DoubleFacedCardTests
{
    private static ScryfallImageUris Img(string url) => new() { Normal = url };

    private static ScryfallCard Transform() => new()
    {
        Name = "Sidequest: Raise a Chocobo // Black Chocobo",
        Layout = "transform",
        TypeLine = "Enchantment // Creature — Bird",
        CardFaces =
        [
            new() { Name = "Sidequest: Raise a Chocobo", OracleText = "When this enchantment enters, create a 2/2 green Bird creature token.", ImageUris = Img("https://img/front.jpg") },
            new() { Name = "Black Chocobo", OracleText = "Flying. {T}: Add {G}.", ImageUris = Img("https://img/back.jpg") },
        ],
    };

    // ---- images ----

    [Fact]
    public void A_single_faced_cards_own_image_wins()
        => Assert.Equal("https://img/plain.jpg",
            new ScryfallCard { ImageUris = Img("https://img/plain.jpg") }.BestImageUrl);

    [Fact]
    public void A_double_faced_card_shows_its_front_face()
        // Front, not back and not both: a list renders one picture, and the
        // front is the half the card is named and slugged for everywhere else.
        => Assert.Equal("https://img/front.jpg", Transform().BestImageUrl);

    [Fact]
    public void The_top_level_image_is_preferred_over_a_faces()
    {
        var c = Transform();
        c.ImageUris = Img("https://img/whole.jpg");

        Assert.Equal("https://img/whole.jpg", c.BestImageUrl);
    }

    [Fact]
    public void A_face_with_no_image_is_skipped_for_one_that_has_it()
        // reversible_card and some tokens carry a face with no art at all.
        => Assert.Equal("https://img/back.jpg", new ScryfallCard
        {
            CardFaces = [new() { Name = "front" }, new() { Name = "back", ImageUris = Img("https://img/back.jpg") }],
        }.BestImageUrl);

    [Fact]
    public void A_card_with_no_image_anywhere_reports_none()
        // 162 printings in the index are genuinely imageless. Null is the
        // honest answer; the renderer puts a placeholder there.
        => Assert.Null(new ScryfallCard { CardFaces = [new() { Name = "front" }] }.BestImageUrl);

    [Fact]
    public void No_faces_and_no_image_reports_none()
        => Assert.Null(new ScryfallCard().BestImageUrl);

    // ---- oracle text ----

    [Fact]
    public void A_single_faced_cards_own_text_wins()
        => Assert.Equal("Draw a card.",
            new ScryfallCard { OracleText = "Draw a card." }.CombinedOracleText);

    [Fact]
    public void Both_faces_text_is_kept()
    {
        // Both, because every consumer asks what the card can do, and a modal
        // land on the back really is a mana source — reading the front alone
        // reported zero mana output for every one of them.
        var text = Transform().CombinedOracleText;

        Assert.Contains("create a 2/2 green Bird", text);
        Assert.Contains("Add {G}", text);
    }

    [Fact]
    public void The_faces_are_separated_so_the_halves_do_not_run_together()
        // Without it the last sentence of the front and the first of the back
        // become one line, which a sentence-scoped classifier reads as a single
        // clause that no printed card has.
        => Assert.Contains("\n//\n", Transform().CombinedOracleText!);

    [Fact]
    public void A_face_with_no_text_is_left_out_rather_than_joined_as_blank()
        => Assert.Equal("Flying.", new ScryfallCard
        {
            CardFaces = [new() { Name = "a" }, new() { Name = "b", OracleText = "Flying." }],
        }.CombinedOracleText);

    [Fact]
    public void A_card_with_no_text_anywhere_reports_none()
        // A vanilla creature has none, and null must not become "".
        => Assert.Null(new ScryfallCard { CardFaces = [new() { Name = "a" }] }.CombinedOracleText);

    [Fact]
    public void Blank_top_level_text_falls_through_to_the_faces()
        // Scryfall writes "" rather than null on some printings, and an empty
        // string would otherwise win and hide both faces.
        => Assert.Equal("Flying.", new ScryfallCard
        {
            OracleText = "   ",
            CardFaces = [new() { Name = "b", OracleText = "Flying." }],
        }.CombinedOracleText);
}
