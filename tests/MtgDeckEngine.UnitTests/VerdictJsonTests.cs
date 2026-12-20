using MtgDeckEngine.Core.Models;
using Xunit;

namespace MtgDeckEngine.UnitTests;

/// <summary>
/// Every wrapper here is one a chat interface really adds around an answer. The
/// partition that matters is readable / unreadable, and the rule on the
/// unreadable side is that it returns nothing rather than throwing: a caller
/// must be able to tell "the answer made no sense" apart from "the request
/// failed".
/// </summary>
public class VerdictJsonTests
{
    private const string One =
        """
        [{"card":"Sol Ring","producesManaInThisDeck":true,"castableByTurn":1,
          "duplicatesExistingRole":null,"requiresMissingEnabler":[],
          "verdict":"keep","evidenceFromOracleText":"{T}: Add {C}{C}."}]
        """;

    [Fact]
    public void A_bare_array_is_read()
        => Assert.Equal("Sol Ring", Assert.Single(VerdictJson.Parse(One)).Card);

    [Fact]
    public void A_fenced_block_is_read()
        => Assert.Single(VerdictJson.Parse($"```json\n{One}\n```"));

    [Fact]
    public void Prose_either_side_is_ignored()
        => Assert.Single(VerdictJson.Parse(
            $"Here are my verdicts:\n\n{One}\n\nLet me know if you want more detail."));

    [Fact]
    public void An_object_wrapping_the_array_is_unwrapped()
        => Assert.Single(VerdictJson.Parse(@"{""verdicts"": " + One + " }"));

    [Fact]
    public void The_snake_case_spelling_also_binds()
    {
        // the prompt asks for camelCase; a responder echoing the wire format of
        // the rest of the API would send snake_case, and the web defaults accept
        // both rather than silently zeroing every field
        var snake =
            """
            [{"card":"Sol Ring","produces_mana_in_this_deck":true,"castable_by_turn":2,
              "requires_missing_enabler":[],"verdict":"keep",
              "evidence_from_oracle_text":"{T}: Add {C}{C}."}]
            """;

        var v = Assert.Single(VerdictJson.Parse(snake));
        Assert.Equal("Sol Ring", v.Card);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    [InlineData("I could not evaluate these cards.")]   // prose, no JSON at all
    [InlineData("""[{"card": "Sol Ring",""")]           // truncated mid-object
    [InlineData("""{"note":"no array here"}""")]        // object with no array
    public void An_unreadable_answer_yields_nothing_and_throws_nothing(string? payload)
        => Assert.Empty(VerdictJson.Parse(payload));

    [Fact]
    public void An_empty_array_is_readable_and_empty()
        => Assert.Empty(VerdictJson.Parse("[]"));

    [Theory]
    // A bracket in the prose is the case that matters: anchoring on the FIRST
    // one parses the prose, fails, and discards an answer that was there.
    [InlineData("Here are the verdicts [one per candidate, as asked]:\n\n")]
    [InlineData("[note] ")]
    [InlineData("{see below} and also [this]\n")]
    public void A_bracket_in_the_prose_before_the_answer_does_not_derail_it(string preamble)
        => Assert.Single(VerdictJson.Parse(preamble + One));

    [Theory]
    // The boundary on MaxStarts (8), which nothing pinned: seven junk brackets
    // leave the answer reachable on the eighth attempt, eight do not. Stated as
    // a limit rather than hidden — a payload past it loses an answer that is
    // really there.
    [InlineData(7, 1)]
    [InlineData(8, 0)]
    [InlineData(40, 0)]
    public void The_scan_gives_up_after_a_bounded_number_of_false_starts(
        int junkBrackets, int expected)
    {
        // Each stray '[' is its own failed start: "[[[…[" then the real array.
        var payload = new string('[', junkBrackets) + One;
        Assert.Equal(expected, VerdictJson.Parse(payload).Count);
    }

    [Fact]
    public void An_unclosed_fence_still_yields_the_array()
        => Assert.Single(VerdictJson.Parse($"```json\n{One}"));

    private const string OneMinimal =
        """[{"card":"Sol Ring","verdict":"keep","evidenceFromOracleText":"{T}: Add {C}{C}."}""";

    [Fact]
    public void A_trailing_comma_inside_the_array_is_tolerated()
        // JSON forbids it and generators emit it anyway.
        => Assert.Single(VerdictJson.Parse(OneMinimal + ",]"));

    [Fact]
    public void A_comment_inside_the_payload_is_skipped()
        => Assert.Single(VerdictJson.Parse(
            OneMinimal + " /* judged against the deck list */ ]"));

    [Fact]
    public void The_first_array_property_wins_when_an_object_has_several()
    {
        // A later array is a different field, not a better guess at the same
        // one. Without the break the last one would win.
        var wrapped = $$"""{"verdicts": {{One}}, "alsoConsidered": [] }""";
        Assert.Single(VerdictJson.Parse(wrapped));
    }
}
