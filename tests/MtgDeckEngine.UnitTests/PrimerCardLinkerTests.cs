using MtgDeckEngine.Core.Models;
using Xunit;

namespace MtgDeckEngine.UnitTests;

public class PrimerCardLinkerTests
{
    private static readonly string[] Deck =
    [
        "Basalt Monolith", "Grim Monolith", "Rings of Brighthearth", "Forsaken Monument",
        "Ashnod's Altar", "Altar of Dementia", "Staff of Compleation", "Staff of Domination",
        "Wurmcoil Engine", "Su-Chi", "Cathodion", "Metalworker", "Voltaic Construct",
        "Manifold Key", "Voltaic Key", "Umbral Mantle", "Cogwork Assembler",
        "Karn, the Great Creator", "Karn, Silver Golem", "Sol Ring", "Soul of New Phyrexia",
        "Painter's Servant", "Grindstone", "Walking Ballista",
    ];

    private static List<string> Names(string line)
        => PrimerCardLinker.Link(line, Deck).Select(m => m.CardName).Distinct().OrderBy(n => n).ToList();

    [Fact]
    public void Links_an_exact_two_card_combo_line()
        => Assert.Equal(
            ["Basalt Monolith", "Rings of Brighthearth"],
            Names("Basalt Monolith + Rings of Brighthearth"));

    [Theory]
    // Every one of these is a real misspelling from the primer this was built
    // against, for a card that deck plays.
    [InlineData("Grimm Monolith + Forsaken Monument", "Grim Monolith")]
    [InlineData("Ashnod's Alter", "Ashnod's Altar")]
    [InlineData("Alter of Dimentia", "Altar of Dementia")]
    [InlineData("Staff of Completion", "Staff of Compleation")]
    public void Tolerates_the_typos_a_person_actually_makes(string line, string expected)
        => Assert.Contains(expected, Names(line));

    [Fact]
    public void Matches_a_card_named_by_a_fragment()
        => Assert.Contains("Wurmcoil Engine", Names("Cathodion/Su-Chi/Wurmcoil"));

    private static List<string> NamesIn(string line, params string[] deck)
        => PrimerCardLinker.Link(line, deck).Select(m => m.CardName).Distinct().OrderBy(n => n).ToList();

    [Fact]
    public void A_fragment_matching_one_card_links_it()
        => Assert.Equal(
            ["Sphinx of Foresight"],
            NamesIn("Sphinx beats", "Sphinx of Foresight", "Walking Ballista"));

    [Fact]
    public void A_fragment_matching_two_cards_links_neither()
        // The creature type of a tribal deck is a leading token of half its
        // names, so the primer says it on every line. Naming the type is not
        // naming a card.
        => Assert.Empty(
            NamesIn("Sphinx beats", "Sphinx of Foresight", "Sphinx of the Final Word"));

    [Fact]
    public void An_exact_shared_key_still_links_every_card()
        // The asymmetry: a key the index holds outright may name a group on
        // purpose ("Any Karn"), where an inferred prefix is just a word.
        => Assert.Equal(2, Names("Any Karn").Count);

    [Fact]
    public void A_slash_separated_pair_links_both_cards()
    {
        var names = Names("Manifold/Voltaic Key + Rings of Brighthearth");

        Assert.Contains("Manifold Key", names);
        Assert.Contains("Voltaic Key", names);
    }

    [Fact]
    public void A_shared_name_links_every_card_that_shares_it()
    {
        // "Any Karn" is how the primer refers to both Karns at once. The comma
        // is where a Magic name stops being the name and starts being the title.
        var names = Names("Any Karn + Voltaic Construct");

        Assert.Contains("Karn, the Great Creator", names);
        Assert.Contains("Karn, Silver Golem", names);
    }

    [Fact]
    public void Prefers_the_longest_match_over_its_parts()
    {
        // "Basalt Monolith" must not come back as a bare "Monolith" hit that
        // also drags in Grim Monolith.
        Assert.Equal(["Basalt Monolith"], Names("Basalt Monolith"));
    }

    [Fact]
    public void Does_not_confuse_two_cards_sharing_a_word()
    {
        Assert.DoesNotContain("Basalt Monolith", Names("Grim Monolith"));
        Assert.DoesNotContain("Staff of Domination", Names("Staff of Compleation"));
    }

    [Fact]
    public void A_short_word_is_never_fuzzy_matched()
    {
        // "Soul" is one edit from "Sol". At four characters that tolerance
        // reaches most short words, so both Sol Ring and Soul of New Phyrexia
        // would light up on either mention.
        Assert.DoesNotContain("Sol Ring", Names("Soul"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Nothing here resembles a card.")]
    public void Lines_with_no_card_yield_nothing(string line)
        => Assert.Empty(Names(line));

    [Fact]
    public void An_empty_deck_links_nothing()
        => Assert.Empty(PrimerCardLinker.Link("Basalt Monolith + Sol Ring", []));

    [Fact]
    public void Reports_where_in_the_line_the_mention_sat()
    {
        const string line = "Use Basalt Monolith here";
        var m = Assert.Single(PrimerCardLinker.Link(line, Deck));

        Assert.Equal("Basalt Monolith", m.CardName);
        Assert.Equal("Basalt Monolith", line.Substring(m.Start, m.Length));
        Assert.True(m.Exact);
    }

    [Fact]
    public void Flags_an_inferred_link_as_not_exact()
        => Assert.False(Assert.Single(PrimerCardLinker.Link("Grimm Monolith", Deck)).Exact);

    // ---- orphans: the primer outliving the list it describes ----

    [Fact]
    public void A_cut_card_still_named_by_the_primer_is_reported()
    {
        // Exactly what happened here: the list lost Grim Monolith to a budget
        // cut and the primer kept building combo lines on it, reading as
        // correct as it ever did.
        string[] shortened = ["Basalt Monolith", "Rings of Brighthearth", "Forsaken Monument"];
        string[] known = [.. shortened, "Grim Monolith", "Mishra's Workshop"];

        var orphans = PrimerCardLinker.Unlinked(
            ["Grimm Monolith + Forsaken Monument + Rings of Brighthearth"], shortened, known);

        Assert.Equal(["Grim Monolith"], orphans);
    }

    [Fact]
    public void A_card_still_in_the_deck_is_not_an_orphan()
    {
        var orphans = PrimerCardLinker.Unlinked(
            ["Basalt Monolith + Rings of Brighthearth"], Deck, Deck);

        Assert.Empty(orphans);
    }
}
