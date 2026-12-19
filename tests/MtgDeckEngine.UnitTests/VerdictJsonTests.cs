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
}
