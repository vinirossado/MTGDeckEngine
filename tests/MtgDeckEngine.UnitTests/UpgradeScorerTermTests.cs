using MtgDeckEngine.Core.Brackets;
using MtgDeckEngine.Core.Models;
using Xunit;

namespace MtgDeckEngine.UnitTests;

/// <summary>
/// One term of the score at a time.
///
/// <see cref="UpgradeScorerTests"/> covers real cards the scorer got wrong, and
/// every case there compares two <i>different</i> cards. That shape cannot pin a
/// term: flip any <c>score +=</c> to <c>score -=</c> and both cards move
/// together, so the inequality survives. Mutation testing put the file at
/// 12.7% — 55 survivors of 63 — with every weight's sign and every threshold's
/// direction reversible against a green suite.
///
/// So these hold everything constant and vary exactly one input, asserting the
/// direction the term is documented to push. Magnitudes are asserted as
/// <i>orderings</i> rather than numbers: the weights live in the scorer, and a
/// test repeating them would only check that two copies of a constant agree.
/// </summary>
public class UpgradeScorerTermTests
{
    private const decimal Cap = 10m;

    /// <summary>
    /// A card with nothing switched on, so each test turns on one thing. Price
    /// is the cap, which zeroes the price term and keeps it out of the way.
    /// </summary>
    private static ScorableCard Card(
        CardRole role = CardRole.Ramp,
        CardFunction functions = CardFunction.ManaProduction,
        int manaOutput = 0,
        decimal? manaValue = 2m,
        decimal? price = Cap,
        params string[] colors)
        => new("card", role, functions, manaOutput, manaValue, price,
               colors.Length == 0 ? null : colors.ToHashSet(StringComparer.OrdinalIgnoreCase));

    private static double Score(ScorableCard candidate, ScorableCard leaving,
                                CardFunction profile = CardFunction.None)
        => UpgradeScorer.Score(candidate, leaving, profile, Cap).Score;

    private static IReadOnlyList<string> Why(ScorableCard candidate, ScorableCard leaving,
                                             CardFunction profile = CardFunction.None)
        => UpgradeScorer.Score(candidate, leaving, profile, Cap).Rationale;

    // ---- role ----

    [Fact]
    public void Sharing_the_role_scores_above_not_sharing_it()
    {
        var leaving = Card(role: CardRole.Ramp);
        Assert.True(
            Score(Card(role: CardRole.Ramp), leaving) > Score(Card(role: CardRole.Draw), leaving),
            "a candidate in the same role must score above one in a different role");
    }

    [Fact]
    public void The_matching_role_is_named_in_the_rationale()
        => Assert.Contains(Why(Card(role: CardRole.Ramp), Card(role: CardRole.Ramp)),
            r => r.Contains("same role (Ramp)", StringComparison.Ordinal));

    [Fact]
    public void A_different_role_is_not_claimed_as_a_match()
        => Assert.DoesNotContain(Why(Card(role: CardRole.Draw), Card(role: CardRole.Ramp)),
            r => r.Contains("same role", StringComparison.Ordinal));

    // ---- shared function labels ----

    [Fact]
    public void Cards_with_no_label_in_common_are_not_described_as_sharing_any()
    {
        // The shared set is an intersection. As a union it is non-empty whenever
        // either card has a label, and the scorer then reports both cards'
        // labels as common ground.
        var why = Why(Card(functions: CardFunction.Stax),
                      Card(functions: CardFunction.Tutor));

        Assert.DoesNotContain(why, r => r.Contains("shares", StringComparison.Ordinal));
    }

    [Fact]
    public void A_label_in_common_is_reported_as_shared()
        => Assert.Contains(
            Why(Card(functions: CardFunction.Stax | CardFunction.Tutor),
                Card(functions: CardFunction.Tutor)),
            r => r.Contains("shares", StringComparison.Ordinal)
              && r.Contains("Tutor", StringComparison.Ordinal));

    [Fact]
    public void More_overlap_scores_above_less()
    {
        var leaving = Card(functions: CardFunction.Stax | CardFunction.Tutor);
        Assert.True(
            Score(Card(functions: CardFunction.Stax | CardFunction.Tutor), leaving)
          > Score(Card(functions: CardFunction.Stax), leaving));
    }

    [Fact]
    public void A_card_with_nothing_in_common_at_all_says_so_instead_of_staying_silent()
        => Assert.Contains(
            Why(Card(role: CardRole.Draw, functions: CardFunction.None, manaValue: 2m),
                Card(role: CardRole.Ramp, functions: CardFunction.None, manaValue: 2m)),
            r => r.Contains("no functional overlap", StringComparison.Ordinal));

    // ---- mana output ----

    [Theory]
    // The guard is `leaving.ManaOutput > 0`: nothing to match at zero, so the
    // term must not fire. 0 is the last value that skips it, 1 the first that
    // applies it.
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void Output_is_only_scored_when_the_card_leaving_made_mana(int leavingOutput, bool scored)
        => Assert.Equal(scored,
            Why(Card(manaOutput: 1), Card(manaOutput: leavingOutput))
                .Any(r => r.Contains("mana", StringComparison.Ordinal)
                       && r.Contains("produces", StringComparison.Ordinal)
                       || r.Contains("matches the", StringComparison.Ordinal)));

    [Fact]
    public void Matching_the_output_scores_above_falling_short_of_it()
    {
        var leaving = Card(manaOutput: 2);
        Assert.True(Score(Card(manaOutput: 2), leaving) > Score(Card(manaOutput: 1), leaving),
            "a full output match must beat a partial one — with the ratio divided "
          + "rather than multiplied the partial match scores higher");
    }

    [Fact]
    public void Producing_more_than_the_card_it_replaces_is_worth_no_more_than_matching_it()
    {
        // The ratio is capped at 1. Uncapped, a big mana rock would outrank an
        // exact replacement by however much it overshoots.
        var leaving = Card(manaOutput: 2);
        Assert.Equal(Score(Card(manaOutput: 2), leaving), Score(Card(manaOutput: 9), leaving), 6);
    }

    [Theory]
    // The wording boundary: equal output "matches", one short is "a downgrade".
    [InlineData(2, "matches the")]
    [InlineData(1, "a downgrade in output")]
    public void The_output_line_says_which_side_of_parity_the_candidate_is_on(
        int candidateOutput, string expected)
        => Assert.Contains(Why(Card(manaOutput: candidateOutput), Card(manaOutput: 2)),
            r => r.Contains(expected, StringComparison.Ordinal));

    // ---- deck fit ----

    [Fact]
    public void Fitting_the_rest_of_the_deck_scores_above_not_fitting_it()
    {
        var card = Card(functions: CardFunction.Stax);
        var leaving = Card(functions: CardFunction.Stax);

        Assert.True(
            Score(card, leaving, profile: CardFunction.Stax)
          > Score(card, leaving, profile: CardFunction.Tutor),
            "a candidate whose labels appear elsewhere in the deck must score above one whose do not");
    }

    // ---- free to deploy ----

    [Fact]
    public void Costing_mana_where_the_card_it_replaces_did_not_is_penalised()
    {
        // This whole branch was unreached: no test replaced a free card. It is
        // the term that keeps a five-mana rock out of a Mox's slot.
        var leaving = Card(functions: CardFunction.ManaProduction | CardFunction.FreeToDeploy);

        Assert.True(
            Score(Card(functions: CardFunction.ManaProduction | CardFunction.FreeToDeploy), leaving)
          > Score(Card(functions: CardFunction.ManaProduction), leaving));
    }

    [Fact]
    public void The_deploy_penalty_is_named_in_the_rationale()
        => Assert.Contains(
            Why(Card(functions: CardFunction.ManaProduction),
                Card(functions: CardFunction.ManaProduction | CardFunction.FreeToDeploy)),
            r => r.Contains("costs mana to deploy where", StringComparison.Ordinal));

    [Fact]
    public void Being_free_when_the_card_it_replaces_was_not_is_never_penalised()
        => Assert.DoesNotContain(
            Why(Card(functions: CardFunction.ManaProduction | CardFunction.FreeToDeploy),
                Card(functions: CardFunction.ManaProduction)),
            r => r.Contains("costs mana to deploy", StringComparison.Ordinal));

    // ---- curve distance ----

    [Fact]
    public void A_bigger_gap_on_the_curve_is_penalised_more()
    {
        var leaving = Card(manaValue: 2m);
        Assert.True(Score(Card(manaValue: 3m), leaving) > Score(Card(manaValue: 7m), leaving));
    }

    [Fact]
    public void The_curve_penalty_stops_growing_once_the_gap_passes_six()
    {
        // Capped at 1. Uncapped, a nine-drop would be penalised half again as
        // much as a seven-drop and the term would dominate everything else.
        var leaving = Card(manaValue: 0m);
        Assert.Equal(Score(Card(manaValue: 6m), leaving), Score(Card(manaValue: 12m), leaving), 6);
    }

    [Fact]
    public void A_gap_below_the_cap_is_penalised_less_than_one_at_it()
    {
        var leaving = Card(manaValue: 0m);
        Assert.True(Score(Card(manaValue: 2m), leaving) > Score(Card(manaValue: 6m), leaving),
            "with the gap multiplied by six rather than divided, both clamp and the two tie");
    }

    [Theory]
    // The rationale fires at a gap of 4 — 3 is the last that stays quiet.
    [InlineData(3, false)]
    [InlineData(4, true)]
    public void Only_a_gap_of_four_or_more_is_called_a_different_point_on_the_curve(
        int candidateMv, bool mentioned)
        => Assert.Equal(mentioned,
            Why(Card(manaValue: candidateMv), Card(manaValue: 0m))
                .Any(r => r.Contains("different point on the curve", StringComparison.Ordinal)));

    [Fact]
    public void A_card_with_no_mana_value_is_not_scored_on_the_curve()
        => Assert.Equal(
            Score(Card(manaValue: null), Card(manaValue: 0m)),
            Score(Card(manaValue: null), Card(manaValue: 9m)), 6);

    // ---- colour coverage ----

    [Fact]
    public void Covering_more_of_the_outgoing_colours_scores_higher()
    {
        var leaving = Card(colors: ["G", "U"]);
        Assert.True(
            Score(Card(colors: ["G", "U"]), leaving) > Score(Card(colors: ["G"]), leaving));
    }

    [Theory]
    // The rationale boundary: full coverage is silent, anything short is not.
    [InlineData(new[] { "G", "U" }, false)]
    [InlineData(new[] { "G" }, true)]
    [InlineData(new[] { "R" }, true)]
    public void Only_incomplete_colour_coverage_is_remarked_on(string[] have, bool mentioned)
        => Assert.Equal(mentioned,
            Why(Card(colors: have), Card(colors: ["G", "U"]))
                .Any(r => r.Contains("colours", StringComparison.Ordinal)));

    [Theory]
    // Zero coverage and partial coverage are different findings, not degrees of
    // one: "none of" versus a percentage.
    [InlineData(new[] { "R" }, "produces none of")]
    // "covers" rather than the rendered percentage: P0 puts a space before the
    // sign in some cultures, and asserting the glyph would make the test an
    // assertion about the machine's locale (rule 04).
    [InlineData(new[] { "G" }, "covers")]
    public void The_colour_line_distinguishes_none_from_some(string[] have, string expected)
        => Assert.Contains(Why(Card(colors: have), Card(colors: ["G", "U"])),
            r => r.Contains(expected, StringComparison.Ordinal));

    [Fact]
    public void A_colourless_card_leaving_takes_the_colour_term_out_of_play()
    {
        // A colourless deck's lands all cover "nothing" perfectly, so the term
        // must drop out rather than score every candidate identically high.
        var leaving = Card(manaOutput: 1);
        Assert.Equal(Score(Card(colors: ["G"]), leaving), Score(Card(), leaving), 6);
    }

    // ---- entering tapped ----

    [Fact]
    public void Entering_tapped_where_the_card_it_replaces_did_not_is_penalised()
    {
        // Both candidates carry one label the outgoing card lacks, so the
        // function-similarity term is identical for the two and the only
        // difference left is the tapped penalty.
        //
        // Comparing a tapped candidate against a bare one instead — the obvious
        // shape, and the one written first — is confounded: EntersTapped is
        // itself a function label, so adding it drops similarity from 1.0 to 0.5
        // and costs more than the penalty does. The penalty could be added
        // instead of subtracted and the comparison still came out the same way.
        var leaving = Card(functions: CardFunction.ManaProduction);
        var tapped = Card(functions: CardFunction.ManaProduction | CardFunction.EntersTapped);
        var untapped = Card(functions: CardFunction.ManaProduction | CardFunction.Recursion);

        Assert.True(Score(untapped, leaving) > Score(tapped, leaving),
            "the tapped candidate must score below an otherwise equally dissimilar one");
    }

    [Fact]
    public void The_tapped_penalty_is_named_in_the_rationale()
        => Assert.Contains(
            Why(Card(functions: CardFunction.ManaProduction | CardFunction.EntersTapped),
                Card(functions: CardFunction.ManaProduction)),
            r => r.Contains("enters tapped where the card it replaces did not",
                            StringComparison.Ordinal));

    [Fact]
    public void Replacing_a_tapland_with_a_tapland_is_not_penalised()
        => Assert.DoesNotContain(
            Why(Card(functions: CardFunction.ManaProduction | CardFunction.EntersTapped),
                Card(functions: CardFunction.ManaProduction | CardFunction.EntersTapped)),
            r => r.Contains("enters tapped where", StringComparison.Ordinal));

    // ---- price, the tiebreak ----

    [Fact]
    public void A_cheaper_candidate_wins_a_tie()
    {
        var leaving = Card();
        Assert.True(Score(Card(price: 1m), leaving) > Score(Card(price: 9m), leaving),
            "with the price divided by the cap the wrong way round the dearer card wins");
    }

    [Theory]
    // The guard is `priceCap > 0`. At zero there is no scale to normalise
    // against, so the term must not fire at all.
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void Price_is_only_scored_against_a_real_cap(int cap, bool differs)
    {
        var leaving = Card();
        var cheap = UpgradeScorer.Score(Card(price: 0m), leaving, CardFunction.None, cap).Score;
        var dear = UpgradeScorer.Score(Card(price: 100m), leaving, CardFunction.None, cap).Score;

        Assert.Equal(differs, Math.Abs(cheap - dear) > 1e-9);
    }

    [Fact]
    public void Price_never_outweighs_function()
    {
        // The documented role of the price term: a tiebreak, never a reason. The
        // dearest candidate that does the job must beat the cheapest that does
        // not.
        var leaving = Card(functions: CardFunction.Stax | CardFunction.Tutor, price: 0m);

        Assert.True(
            Score(Card(functions: CardFunction.Stax | CardFunction.Tutor, price: Cap), leaving)
          > Score(Card(functions: CardFunction.None, price: 0m), leaving));
    }

    // ---- the deck profile ----

    [Fact]
    public void A_profile_is_the_union_of_every_card_in_it()
    {
        // As an intersection it collapses to None for any deck with two
        // dissimilar cards, and the deck-fit term dies silently.
        var profile = UpgradeScorer.Profile(
            [CardFunction.Stax, CardFunction.Tutor, CardFunction.Stax]);

        Assert.True(profile.HasFlag(CardFunction.Stax));
        Assert.True(profile.HasFlag(CardFunction.Tutor));
    }

    [Fact]
    public void An_empty_deck_profiles_as_nothing()
        => Assert.Equal(CardFunction.None, UpgradeScorer.Profile([]));

    [Fact]
    public void A_repeated_label_does_not_cancel_itself_out()
        // Exclusive-or would: two copies of the same card leave the label unset.
        => Assert.True(UpgradeScorer.Profile([CardFunction.Stax, CardFunction.Stax])
            .HasFlag(CardFunction.Stax));
}
