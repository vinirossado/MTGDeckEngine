using MtgDeckEngine.Core.Models;
using Xunit;

namespace MtgDeckEngine.UnitTests;

/// <summary>
/// The failing cases are answers that were actually given about a real
/// colourless deck — by this engine, and by me — and accepted at the time
/// because nothing checked them.
/// </summary>
public class VerdictValidatorTests
{
    private const string MoxAmberOracle =
        "{T}: Add one mana of any color among legendary creatures and planeswalkers you control.";

    private const string SolRingOracle = "{T}: Add {C}{C}.";

    private static Dictionary<string, string?> Oracles(params (string Card, string? Text)[] cards)
        => cards.ToDictionary(c => c.Card, c => c.Text, StringComparer.OrdinalIgnoreCase);

    private static CandidateVerdict Verdict(
        string card, string evidence, string verdict = "reject",
        bool producesMana = false, int? castableByTurn = 1,
        string? duplicates = null, string[]? missing = null)
        => new(card, producesMana, castableByTurn, duplicates, missing ?? [], verdict, evidence);

    // ---- the check that earns the feature ----

    [Fact]
    public void A_quote_that_is_not_in_the_card_disqualifies_the_verdict()
    {
        // The exact shape of the error this exists to catch: a confident,
        // plausible, well-formed claim citing text the card does not contain.
        var result = VerdictValidator.Check(
            [Verdict("Mox Amber", "taps for one mana of any color", producesMana: true, verdict: "keep")],
            Oracles(("Mox Amber", MoxAmberOracle)));

        var check = Assert.Single(result.Checks);
        Assert.False(check.Accepted);
        Assert.Contains(check.Problems, p => p.Contains("does not appear", StringComparison.Ordinal));
        Assert.Empty(result.Keep);
    }

    [Fact]
    public void A_real_quote_is_accepted()
    {
        var result = VerdictValidator.Check(
            [Verdict("Mox Amber",
                "among legendary creatures and planeswalkers you control",
                missing: ["a legendary creature or planeswalker with a colour"])],
            Oracles(("Mox Amber", MoxAmberOracle)));

        Assert.True(Assert.Single(result.Checks).Accepted);
    }

    [Theory]
    // typography a copy-paste mangles: curly quotes, em dashes, run-together
    // whitespace. The quote is still the card's text and must pass.
    [InlineData("Add one mana of any color among legendary creatures")]
    [InlineData("ADD ONE MANA OF ANY COLOR AMONG LEGENDARY CREATURES")]
    [InlineData("add  one   mana  of any color among legendary creatures")]
    [InlineData("\n  Add one mana of any color among legendary creatures  \n")]
    public void The_quote_is_compared_on_content_not_typography(string evidence)
        => Assert.True(Assert.Single(
            VerdictValidator.Check([Verdict("Mox Amber", evidence)],
                Oracles(("Mox Amber", MoxAmberOracle))).Checks).Accepted);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{T}: Add")]          // in the text, but proves nothing
    public void A_missing_or_tiny_quote_is_not_evidence(string evidence)
        => Assert.False(Assert.Single(
            VerdictValidator.Check([Verdict("Sol Ring", evidence)],
                Oracles(("Sol Ring", SolRingOracle))).Checks).Accepted);

    [Fact]
    public void A_card_with_no_rules_text_cannot_be_quoted()
        => Assert.False(Assert.Single(
            VerdictValidator.Check([Verdict("Island", "taps for blue mana")],
                Oracles(("Island", null))).Checks).Accepted);

    // ---- drift between question and answer ----

    [Fact]
    public void A_verdict_about_a_card_nobody_asked_about_is_reported()
    {
        var result = VerdictValidator.Check(
            [Verdict("Black Lotus", "Add three mana of any one color")],
            Oracles(("Sol Ring", SolRingOracle)));

        Assert.Equal(["Black Lotus"], result.NotAsked);
        Assert.Empty(result.Checks);
    }

    [Fact]
    public void A_candidate_with_no_verdict_is_reported()
    {
        var result = VerdictValidator.Check(
            [Verdict("Sol Ring", "{T}: Add {C}{C}.", verdict: "keep", producesMana: true)],
            Oracles(("Sol Ring", SolRingOracle), ("Mox Amber", MoxAmberOracle)));

        Assert.Equal(["Mox Amber"], result.Unanswered);
    }

    [Fact]
    public void An_empty_answer_leaves_every_candidate_unanswered()
    {
        var result = VerdictValidator.Check(
            [], Oracles(("Sol Ring", SolRingOracle), ("Mox Amber", MoxAmberOracle)));

        Assert.Equal(2, result.Unanswered.Count);
        Assert.Empty(result.Keep);
    }

    // ---- shape ----

    [Theory]
    [InlineData("maybe")]
    [InlineData("yes")]
    [InlineData("")]
    public void An_unknown_verdict_word_is_rejected(string word)
        => Assert.Contains(
            Assert.Single(VerdictValidator.Check(
                [Verdict("Sol Ring", "{T}: Add {C}{C}.", verdict: word)],
                Oracles(("Sol Ring", SolRingOracle))).Checks).Problems,
            p => p.Contains("keep/reject/unsure", StringComparison.Ordinal));

    [Fact]
    public void A_rejection_must_say_which_condition_failed()
    {
        // Every field says the card is fine, and the verdict says reject. That
        // is an opinion in the shape of a finding.
        var result = VerdictValidator.Check(
            [Verdict("Sol Ring", "{T}: Add {C}{C}.", verdict: "reject",
                producesMana: true, castableByTurn: 1)],
            Oracles(("Sol Ring", SolRingOracle)));

        Assert.Contains(Assert.Single(result.Checks).Problems,
            p => p.Contains("without stating", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(21)]
    public void An_impossible_turn_number_is_rejected(int turn)
        => Assert.Contains(
            Assert.Single(VerdictValidator.Check(
                [Verdict("Sol Ring", "{T}: Add {C}{C}.", castableByTurn: turn)],
                Oracles(("Sol Ring", SolRingOracle))).Checks).Problems,
            p => p.Contains("plausible game", StringComparison.Ordinal));

    [Theory]
    [InlineData(1)]
    [InlineData(20)]
    public void The_turn_bounds_themselves_are_allowed(int turn)
        => Assert.DoesNotContain(
            Assert.Single(VerdictValidator.Check(
                [Verdict("Sol Ring", "{T}: Add {C}{C}.", castableByTurn: turn)],
                Oracles(("Sol Ring", SolRingOracle))).Checks).Problems,
            p => p.Contains("plausible game", StringComparison.Ordinal));

    [Fact]
    public void Keep_returns_only_verdicts_that_survived_the_check()
    {
        var result = VerdictValidator.Check(
            [
                Verdict("Sol Ring", "{T}: Add {C}{C}.", verdict: "keep", producesMana: true),
                Verdict("Mox Amber", "taps for any colour", verdict: "keep", producesMana: true),
            ],
            Oracles(("Sol Ring", SolRingOracle), ("Mox Amber", MoxAmberOracle)));

        var kept = Assert.Single(result.Keep);
        Assert.Equal("Sol Ring", kept.Card);
    }
}
