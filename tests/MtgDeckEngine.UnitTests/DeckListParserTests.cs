using MtgDeckEngine.Core.Models;
using Xunit;

namespace MtgDeckEngine.UnitTests;

public class DeckListParserTests
{
    private static List<DeckListEntry> Parse(string text) => DeckListParser.Parse(text).ToList();

    // ---- quantity prefix: the valid forms, then the boundary ----

    [Theory]
    [InlineData("1 Sol Ring", "Sol Ring", 1)]
    [InlineData("1x Sol Ring", "Sol Ring", 1)]
    [InlineData("4X Lightning Bolt", "Lightning Bolt", 4)]
    [InlineData("12 Island", "Island", 12)]
    [InlineData("Sol Ring", "Sol Ring", 1)]            // no count at all
    public void Reads_the_quantity_prefix(string line, string name, int qty)
    {
        var e = Assert.Single(Parse(line));
        Assert.Equal(name, e.Name);
        Assert.Equal(qty, e.Quantity);
    }

    [Theory]
    [InlineData("0 Sol Ring")]
    [InlineData("-1 Sol Ring")]
    public void A_non_positive_count_drops_the_line(string line)
        => Assert.Empty(Parse(line));

    [Fact]
    public void One_is_the_first_count_that_yields_a_card()
    {
        // Boundary pair with the case above: 0 drops, 1 keeps.
        var e = Assert.Single(Parse("1 Sol Ring"));
        Assert.Equal(1, e.Quantity);
    }

    [Fact]
    public void A_name_that_starts_with_a_digit_is_not_eaten_as_a_count()
    {
        // "1996 World Champion" would lose its first word to a naive split.
        var e = Assert.Single(Parse("1 1996 World Champion"));
        Assert.Equal("1996 World Champion", e.Name);
        Assert.Equal(1, e.Quantity);
    }

    // ---- printing metadata ----

    [Theory]
    [InlineData("1 Sol Ring (CMR) 472")]
    [InlineData("1 Sol Ring (CMR) 472 *F*")]
    [InlineData("Sol Ring (CMR) 472")]
    public void Strips_set_collector_and_foil_suffixes(string line)
        => Assert.Equal("Sol Ring", Assert.Single(Parse(line)).Name);

    [Fact]
    public void Keeps_a_double_faced_name_whole()
    {
        var e = Assert.Single(Parse("1 Wandering Archaic // Explore the Vastlands"));
        Assert.Equal("Wandering Archaic // Explore the Vastlands", e.Name);
    }

    // ---- sections ----

    [Fact]
    public void Markdown_fenced_sections_mark_the_command_zone()
    {
        var list = Parse("""
            ~~Commanders~~
            1 Kinnan, Bonder Prodigy

            ~~Mainboard~~
            1 Sol Ring
            """);

        Assert.Equal(2, list.Count);
        Assert.True(list[0].IsCommander);
        Assert.False(list[1].IsCommander);
    }

    [Theory]
    [InlineData("Commander")]
    [InlineData("Commanders")]
    [InlineData("Command Zone")]
    [InlineData("COMMANDER:")]
    [InlineData("Commander (1)")]
    public void Bare_colon_and_counted_command_zone_headers_all_work(string header)
    {
        var list = Parse($"{header}\n1 Kinnan, Bonder Prodigy");
        Assert.True(Assert.Single(list).IsCommander);
    }

    [Fact]
    public void A_card_named_like_a_header_is_not_a_header()
    {
        // "1 Commander's Sphere" carries a quantity; headers never do.
        var e = Assert.Single(Parse("1 Commander's Sphere"));
        Assert.Equal("Commander's Sphere", e.Name);
        Assert.False(e.IsCommander);
    }

    [Theory]
    [InlineData("Sideboard")]
    [InlineData("SIDEBOARD:")]
    [InlineData("Maybeboard (7)")]
    [InlineData("Considering")]
    public void Everything_after_a_non_deck_section_is_dropped(string header)
    {
        var list = Parse($"1 Sol Ring\n{header}\n1 Mana Crypt\n1 Black Lotus");

        var e = Assert.Single(list);
        Assert.Equal("Sol Ring", e.Name);
    }

    // ---- line noise ----

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\n\n\n")]
    public void Blank_input_yields_nothing(string text)
        => Assert.Empty(Parse(text));

    [Theory]
    [InlineData("// a comment")]
    [InlineData("# a comment")]
    public void Comments_are_skipped(string line)
        => Assert.Empty(Parse(line));

    [Fact]
    public void Handles_literal_backslash_n_escapes()
    {
        // TopDeck.gg delivers a whole list as one string with embedded escapes.
        var list = Parse("1 Sol Ring\\n1 Mana Vault");

        Assert.Equal(2, list.Count);
        Assert.Equal("Sol Ring", list[0].Name);
        Assert.Equal("Mana Vault", list[1].Name);
    }

    [Theory]
    [InlineData("1 Sol Ring\r\n1 Mana Vault")]
    [InlineData("1 Sol Ring\r1 Mana Vault")]
    public void Handles_windows_and_classic_mac_line_endings(string text)
        => Assert.Equal(2, Parse(text).Count);

    // ---- round trip with the exporter ----

    [Fact]
    public void Round_trips_through_the_exporter()
    {
        // The parser is the exporter's inverse, so what the engine writes must be
        // what it can read back — including the trailing commander block, which
        // the exporter separates by a blank line rather than a header.
        var cards = new[] { "Sol Ring", "Mana Vault", "Island", "Island" };
        var text = DeckTextExporter.ToText(cards, commanderName: "Kinnan, Bonder Prodigy");

        var parsed = Parse(text);
        var total = parsed.Sum(e => e.Quantity);

        Assert.Equal(cards.Length + 1, total);
        Assert.Contains(parsed, e => e.Name == "Island" && e.Quantity == 2);
        Assert.Contains(parsed, e => e.Name == "Kinnan, Bonder Prodigy");
    }

    [Fact]
    public void The_round_trip_keeps_the_commander_a_commander()
    {
        // Asserting the name survived was not enough. The exporter used to mark
        // the command zone with a blank line and the parser reads headers, so a
        // deck exported and re-imported came back with its commander demoted to
        // an ordinary card — and an empty commander slug silently disables every
        // colour-identity filter downstream.
        var text = DeckTextExporter.ToText(
            ["Sol Ring", "Island"], commanderName: "Kinnan, Bonder Prodigy");

        var parsed = Parse(text);

        var commander = Assert.Single(parsed, e => e.IsCommander);
        Assert.Equal("Kinnan, Bonder Prodigy", commander.Name);
        Assert.All(parsed.Where(e => !e.IsCommander),
            e => Assert.NotEqual("Kinnan, Bonder Prodigy", e.Name));
    }
}
