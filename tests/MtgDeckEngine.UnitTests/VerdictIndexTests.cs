using MtgDeckEngine.Core.Interfaces;
using MtgDeckEngine.Core.Models;
using Xunit;

namespace MtgDeckEngine.UnitTests;

/// <summary>
/// The index exists because the scorer cannot ask whether <i>this</i> deck meets
/// a card's conditions. These cases are the ones that made that concrete on a
/// real Xyris list.
/// </summary>
public class VerdictIndexTests
{
    private const string CommonsOracle =
        "This land enters tapped unless you control a planeswalker.\n{T}: Add {G} or {U}.";

    private const string PoolOracle =
        "({T}: Add {G} or {U}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped.";

    private static VerdictIndex Index(params CandidateVerdict[] verdicts)
    {
        var oracles = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase)
        {
            ["Transformative Commons"] = CommonsOracle,
            ["Breeding Pool"] = PoolOracle,
        };
        return VerdictIndex.FromChecked(VerdictValidator.Check(verdicts, oracles));
    }

    private static CandidateVerdict Verdict(
        string card, string verdict, string evidence,
        bool producesMana = true, int? castableByTurn = 1,
        string? duplicates = null, string[]? missing = null)
        => new(card, producesMana, castableByTurn, duplicates, missing ?? [], verdict, evidence);

    private static SwapCandidate Candidate(string name, double score)
        => new(name, 1m, "Land", null, null, false, null, 1, score, ["scored by the engine"]);

    // ---- the invariant the whole feature rests on ----

    [Fact]
    public void A_verdict_that_failed_the_evidence_check_changes_nothing()
    {
        // "enters the battlefield tapped" is the pre-2024 wording. Plausible,
        // confident, and absent from the card — so it must not move a ranking.
        var index = Index(Verdict("Transformative Commons", "reject",
            "enters the battlefield tapped unless you control a planeswalker"));

        Assert.Equal(CandidateStanding.Unknown, index.StandingOf("Transformative Commons"));
        Assert.Null(index.ReasonFor("Transformative Commons"));

        var (kept, rejected) = index.Partition(
            [Candidate("Transformative Commons", 5.0)], c => c.Name, c => c.Score);

        Assert.Single(kept);
        Assert.Empty(rejected);
    }

    [Fact]
    public void A_rejection_with_real_evidence_removes_the_candidate_and_says_why()
    {
        var index = Index(Verdict("Transformative Commons", "reject",
            "This land enters tapped unless you control a planeswalker",
            missing: ["a planeswalker, which this deck runs none of"]));

        var (kept, rejected) = index.Partition(
            [Candidate("Transformative Commons", 9.0)], c => c.Name, c => c.Score);

        Assert.Empty(kept);
        var only = Assert.Single(rejected);
        Assert.Equal("Transformative Commons", only.Card);
        Assert.Contains("a planeswalker", only.Reason, StringComparison.Ordinal);
        // the quote travels with the reason: the reader sees what was checked
        Assert.Contains("enters tapped unless", only.Reason, StringComparison.Ordinal);
    }

    // ---- the three standings ----

    [Theory]
    [InlineData("keep", CandidateStanding.Confirmed)]
    [InlineData("reject", CandidateStanding.Rejected)]
    [InlineData("unsure", CandidateStanding.Doubtful)]
    public void Each_verdict_word_maps_to_its_standing(string word, CandidateStanding expected)
        => Assert.Equal(expected, Index(Verdict("Breeding Pool", word,
                "you may pay 2 life. If you don't, it enters tapped",
                missing: word == "reject" ? ["something"] : null))
            .StandingOf("Breeding Pool"));

    [Fact]
    public void A_card_nobody_reviewed_is_unknown()
        => Assert.Equal(CandidateStanding.Unknown, VerdictIndex.Empty.StandingOf("Sol Ring"));

    [Fact]
    public void An_empty_index_keeps_every_candidate_in_score_order()
    {
        var (kept, rejected) = VerdictIndex.Empty.Partition(
            [Candidate("low", 1.0), Candidate("high", 9.0)], c => c.Name, c => c.Score);

        Assert.Equal(["high", "low"], kept.Select(c => c.Name));
        Assert.Empty(rejected);
    }

    // ---- ordering: standing first, score second ----

    [Fact]
    public void A_confirmation_does_not_move_the_card()
    {
        // The defect this asserts against was found on a live run, not here: a
        // keep given for the Tropical Island slot promoted Breeding Pool (G/U)
        // to the top of the Taiga (R/G) shortlist too, and Time Reversal — not a
        // land — above every land. A keep says the card is sound, not that it
        // wins every slot.
        var index = Index(Verdict("Breeding Pool", "keep",
            "you may pay 2 life. If you don't, it enters tapped"));

        var (kept, _) = index.Partition(
            [Candidate("better for this slot", 9.0), Candidate("Breeding Pool", 1.0)],
            c => c.Name, c => c.Score);

        Assert.Equal("better for this slot", kept[0].Name);
        // it is still marked as reviewed, which is what a keep is worth
        Assert.Equal(CandidateStanding.Confirmed, index.StandingOf("Breeding Pool"));
        Assert.Contains("confirmed on review", index.ReasonFor("Breeding Pool")!, StringComparison.Ordinal);
    }

    [Fact]
    public void A_rejection_still_applies_to_every_slot()
    {
        // The negative direction is slot-independent: a card that needs an
        // enabler this deck lacks lacks it whichever cut it was offered for.
        var index = Index(Verdict("Transformative Commons", "reject",
            "This land enters tapped unless you control a planeswalker",
            missing: ["a planeswalker"]));

        foreach (var score in new[] { 9.0, 0.1 })
        {
            var (kept, rejected) = index.Partition(
                [Candidate("Transformative Commons", score)], c => c.Name, c => c.Score);
            Assert.Empty(kept);
            Assert.Single(rejected);
        }
    }

    [Fact]
    public void A_doubtful_card_sinks_below_an_unreviewed_one_with_a_lower_score()
    {
        var index = Index(Verdict("Breeding Pool", "unsure",
            "you may pay 2 life. If you don't, it enters tapped"));

        var (kept, _) = index.Partition(
            [Candidate("Breeding Pool", 9.0), Candidate("unreviewed", 1.0)],
            c => c.Name, c => c.Score);

        Assert.Equal("unreviewed", kept[0].Name);
    }

    // ---- the reason text ----

    [Theory]
    // the boundary on "late enough to be worth saying": 5 is not late, 6 is
    [InlineData(5, false)]
    [InlineData(6, true)]
    public void Only_a_genuinely_late_turn_is_reported_as_late(int turn, bool mentioned)
    {
        var reason = Index(Verdict("Breeding Pool", "unsure",
            "you may pay 2 life. If you don't, it enters tapped",
            castableByTurn: turn)).ReasonFor("Breeding Pool")!;

        Assert.Equal(mentioned, reason.Contains("not deployable", StringComparison.Ordinal));
    }

    [Fact]
    public void A_card_that_was_never_a_mana_source_is_not_accused_of_making_no_mana()
    {
        // producesManaInThisDeck is false for every non-mana card, so printing it
        // as a finding would put a reason on cards it says nothing about.
        var reason = Index(Verdict("Breeding Pool", "unsure",
            "As this land enters, you may pay 2 life",
            producesMana: false)).ReasonFor("Breeding Pool")!;

        Assert.DoesNotContain("produces no usable mana", reason, StringComparison.Ordinal);
    }

    [Fact]
    public void A_mana_card_that_makes_nothing_here_says_so()
    {
        var reason = Index(Verdict("Transformative Commons", "reject",
            "{T}: Add {G} or {U}.", producesMana: false,
            missing: ["a planeswalker"])).ReasonFor("Transformative Commons")!;

        Assert.Contains("produces no usable mana in this deck", reason, StringComparison.Ordinal);
    }

    [Fact]
    public void A_duplicated_role_is_named_in_the_reason()
        => Assert.Contains("duplicates a role the deck already covers (wheel)",
            Index(Verdict("Breeding Pool", "reject",
                "you may pay 2 life. If you don't, it enters tapped",
                duplicates: "wheel")).ReasonFor("Breeding Pool")!,
            StringComparison.Ordinal);

    // ---- gaps mutation testing found ----

    [Fact]
    public void An_index_with_no_verdicts_reports_itself_empty()
    {
        Assert.True(VerdictIndex.Empty.IsEmpty);
        Assert.False(Index(Verdict("Breeding Pool", "keep",
            "you may pay 2 life. If you don't, it enters tapped")).IsEmpty);
    }

    [Fact]
    public void A_verdict_with_nothing_wrong_reads_as_a_bare_confirmation()
    {
        // Every condition fine and nothing to report: the reason must not end up
        // as "confirmed on review: " with an empty list after the colon.
        var reason = Index(Verdict("Breeding Pool", "keep",
            "you may pay 2 life. If you don't, it enters tapped",
            castableByTurn: 1)).ReasonFor("Breeding Pool")!;

        Assert.DoesNotContain("review:", reason, StringComparison.Ordinal);
        Assert.StartsWith("confirmed on review \u2014", reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("reject", "rejected on review")]
    [InlineData("unsure", "flagged on review")]
    [InlineData("keep", "confirmed on review")]
    public void Each_standing_leads_its_reason_with_its_own_wording(string word, string lead)
        => Assert.StartsWith(lead,
            Index(Verdict("Breeding Pool", word,
                "you may pay 2 life. If you don't, it enters tapped",
                missing: word == "reject" ? ["something"] : null)).ReasonFor("Breeding Pool")!,
            StringComparison.Ordinal);

    [Fact]
    public void A_blank_entry_in_the_enabler_list_is_not_reported_as_a_condition()
    {
        // An answer padding the array with "" would otherwise produce "needs ".
        var reason = Index(Verdict("Breeding Pool", "unsure",
            "you may pay 2 life. If you don't, it enters tapped",
            missing: ["", "   ", "a real condition"])).ReasonFor("Breeding Pool")!;

        Assert.Contains("needs a real condition", reason, StringComparison.Ordinal);
        Assert.DoesNotContain("needs;", reason, StringComparison.Ordinal);
        Assert.DoesNotContain("needs \u2014", reason, StringComparison.Ordinal);
    }

    [Fact]
    public void A_verdict_that_cannot_be_deployed_at_all_says_so()
        => Assert.Contains("this deck cannot deploy it",
            Index(Verdict("Breeding Pool", "reject",
                "you may pay 2 life. If you don't, it enters tapped",
                castableByTurn: null)).ReasonFor("Breeding Pool")!,
            StringComparison.Ordinal);

    [Fact]
    public void The_quote_closes_every_reason_whatever_the_standing()
        => Assert.EndsWith("\u201d",
            Index(Verdict("Breeding Pool", "keep",
                "you may pay 2 life. If you don't, it enters tapped")).ReasonFor("Breeding Pool")!,
            StringComparison.Ordinal);
}
