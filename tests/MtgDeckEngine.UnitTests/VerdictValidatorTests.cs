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

    [Theory]
    // The boundary on MinEvidenceChars, which nothing pinned: 11 characters is
    // the last quote rejected as too short, 12 the first accepted. Mutation
    // found this — `<` survived being flipped to `<=` because every existing
    // case sat three characters clear of the limit on one side or the other.
    [InlineData(11, false)]
    [InlineData(12, true)]
    public void The_shortest_acceptable_quote_is_exactly_the_minimum(int length, bool accepted)
    {
        var oracle = new string('a', 40);
        var quote = new string('a', length);

        Assert.Equal(accepted, Assert.Single(
            VerdictValidator.Check([Verdict("Filler", quote)],
                Oracles(("Filler", oracle))).Checks).Accepted);
    }

    [Fact]
    public void A_quote_too_long_for_the_message_is_shortened_rather_than_dropped()
    {
        // The problem text truncates at 60 characters. Worth a case because the
        // reader needs enough of the quote to recognise which claim failed.
        var quote = new string('z', 80);

        var problem = Assert.Single(Assert.Single(
            VerdictValidator.Check([Verdict("Sol Ring", quote)],
                Oracles(("Sol Ring", SolRingOracle))).Checks).Problems);

        Assert.Contains("...", problem, StringComparison.Ordinal);
        Assert.Contains(new string('z', 57), problem, StringComparison.Ordinal);
    }

    [Theory]
    // the truncation boundary itself: 60 passes through whole, 61 is cut
    [InlineData(60, false)]
    [InlineData(61, true)]
    public void Only_a_quote_past_sixty_characters_is_truncated(int length, bool truncated)
    {
        var problem = Assert.Single(Assert.Single(
            VerdictValidator.Check([Verdict("Sol Ring", new string('z', length))],
                Oracles(("Sol Ring", SolRingOracle))).Checks).Problems);

        Assert.Equal(truncated, problem.Contains("...", StringComparison.Ordinal));
    }

    [Theory]
    // Normalize collapses whitespace runs; leading and trailing whitespace is
    // trimmed on both sides, so a quote padded either way still matches.
    [InlineData("\t\t{T}: Add {C}{C}.")]
    [InlineData("{T}: Add {C}{C}.\n\n")]
    [InlineData("\n {T}:  Add {C}{C}. \t")]
    public void Padding_on_either_end_of_the_quote_does_not_break_the_match(string evidence)
        => Assert.True(Assert.Single(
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

    // ---- gaps mutation testing found ----

    [Fact]
    public void Unanswered_candidates_come_back_in_a_stable_order()
    {
        // One element cannot pin an ordering, so OrderBy survived being flipped
        // to OrderByDescending. A report that reshuffles between runs makes two
        // runs impossible to diff.
        var result = VerdictValidator.Check(
            [],
            Oracles(("Zephyr Scribe", "x"), ("Arcane Signet", "y"), ("Mox Amber", MoxAmberOracle)));

        Assert.Equal(["Arcane Signet", "Mox Amber", "Zephyr Scribe"], result.Unanswered);
    }

    [Fact]
    public void A_quote_missing_a_space_the_card_has_is_not_a_quote()
    {
        // Normalize collapses runs of whitespace; it must not remove whitespace
        // outright. With spaces stripped, "Addone mana" would match a card that
        // says "Add one mana" — a paraphrase laundered into a citation. Every
        // mutant in the whitespace branch survived until this case existed,
        // because both sides go through the same function and a consistently
        // wrong transformation still matches itself.
        var result = VerdictValidator.Check(
            [Verdict("Mox Amber", "Addone mana of any color among legendary")],
            Oracles(("Mox Amber", MoxAmberOracle)));

        Assert.False(Assert.Single(result.Checks).Accepted);
    }

    [Fact]
    public void A_run_of_whitespace_in_the_card_still_matches_a_single_space()
        => Assert.True(Assert.Single(VerdictValidator.Check(
            [Verdict("Spaced", "Add one mana of any color")],
            Oracles(("Spaced", "Add  one\tmana   of any color"))).Checks).Accepted);
}
