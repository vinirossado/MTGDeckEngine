using MtgDeckEngine.Core.Models;
using Xunit;

namespace MtgDeckEngine.UnitTests;

/// <summary>
/// One real wording per alternative of each pattern.
///
/// The labels are keyword regexes built as alternations — Stax alone has seven
/// branches — and a test that only exercises one branch leaves the rest
/// deletable. Mutation testing made that concrete: replacing any single
/// alternative with the empty string removed a wording the classifier is
/// supposed to recognise, and the suite stayed green.
///
/// So each case below is a wording that matches <b>exactly one</b> branch, which
/// is what makes deleting that branch observable. It doubles as the list of what
/// the classifier actually recognises — the thing CLAUDE.md warns is "keyword
/// regexes, not a rules engine", and therefore worth writing down.
/// </summary>
public class CardFunctionWordingTests
{
    private static CardFunction Classify(string oracle, string typeLine = "Enchantment")
        => CardFunctions.Classify(typeLine, oracle, 3m);

    [Theory]
    // --- Stax: seven branches, all distinct wordings on real cards ---
    [InlineData("Creature spells cost {1} more to cast.", CardFunction.Stax)]
    [InlineData("Lands don't untap during their controllers' untap steps.", CardFunction.Stax)]
    [InlineData("This permanent doesn't untap during your untap step.", CardFunction.Stax)]
    [InlineData("Target permanent can't untap during its controller's next untap step.", CardFunction.Stax)]
    [InlineData("Players skip their draw steps.", CardFunction.Stax)]
    [InlineData("Players can't search libraries.", CardFunction.Stax)]
    [InlineData("Each opponent sacrifices an attacking creature.", CardFunction.Stax)]
    [InlineData("An opponent can't cast more than one spell each turn.", CardFunction.Stax)]

    // --- Untapper: three branches ---
    [InlineData("{T}: Untap target artifact.", CardFunction.Untapper)]
    [InlineData("Untap each creature you control.", CardFunction.Untapper)]
    [InlineData("You may untap that permanent.", CardFunction.Untapper)]

    // --- ArtifactMatters: five branches ---
    [InlineData("Artifacts you control have indestructible.", CardFunction.ArtifactMatters)]
    [InlineData("Whenever you cast an artifact spell, scry 1.", CardFunction.ArtifactMatters)]
    [InlineData("Whenever an artifact enters, scry 1.", CardFunction.ArtifactMatters)]
    [InlineData("You gain life equal to the number of artifacts.", CardFunction.ArtifactMatters)]
    [InlineData("Target artifact creature gets +2/+2 until end of turn.", CardFunction.ArtifactMatters)]

    // --- Interaction: three branches ---
    [InlineData("Destroy target creature.", CardFunction.Interaction)]
    [InlineData("Exile all creatures.", CardFunction.Interaction)]
    [InlineData("Counter target spell.", CardFunction.Interaction)]

    // --- Recursion: three branches ---
    [InlineData("Return target creature card from your graveyard to your hand.", CardFunction.Recursion)]
    [InlineData("Put that card from your graveyard to the battlefield.", CardFunction.Recursion)]
    [InlineData("Return a random card from your graveyard to your hand.", CardFunction.Recursion)]

    // --- CardAdvantage: two branches ---
    [InlineData("Draw three cards.", CardFunction.CardAdvantage)]
    [InlineData("You draw cards equal to the number of creatures you control.", CardFunction.CardAdvantage)]

    // --- SacrificeOutlet: the four permanent types it accepts ---
    [InlineData("Sacrifice a creature: Scry 1.", CardFunction.SacrificeOutlet)]
    [InlineData("Sacrifice an artifact: Scry 1.", CardFunction.SacrificeOutlet)]
    [InlineData("Sacrifice another permanent: Scry 1.", CardFunction.SacrificeOutlet)]
    [InlineData("Sacrifice target token: Scry 1.", CardFunction.SacrificeOutlet)]
    public void A_wording_the_classifier_claims_to_recognise_is_recognised(
        string oracle, CardFunction expected)
        => Assert.True(Classify(oracle).HasFlag(expected),
            $"'{oracle}' should carry {expected}");

    // --- the wheel's two shapes, which share almost no words ---

    [Theory]
    [InlineData("Each player discards their hand, then draws seven cards.")]
    [InlineData("Each player shuffles their hand and graveyard into their library, then draws seven cards.")]
    [InlineData("Each player discards their hand, then draws cards equal to the greatest number of cards a player discarded this way.")]
    public void Every_wheel_wording_is_recognised(string oracle)
        => Assert.True(Classify(oracle, "Sorcery").HasFlag(CardFunction.WheelEffect));

    [Fact]
    public void A_wheel_clause_split_across_lines_is_still_a_wheel()
    {
        // This is what RegexOptions.Singleline buys: the span between "each
        // player shuffles" and "draws" is matched with `.`, which skips newlines
        // only under that option. Asserted because the option is otherwise
        // invisible — no card in the index happens to wrap here, so removing it
        // changed nothing observable.
        Assert.True(Classify(
            "Each player shuffles their hand and graveyard into their library,\nthen draws seven cards.",
            "Sorcery").HasFlag(CardFunction.WheelEffect));
    }

    [Fact]
    public void A_recursion_clause_split_across_lines_is_still_recursion()
        // "to your hand", not "to the battlefield": the battlefield wording is
        // its own branch and matches with no `.` in play, so the first version of
        // this test passed whether Singleline was set or not.
        => Assert.True(Classify(
            "Return target creature card\nfrom your graveyard to your hand.",
            "Sorcery").HasFlag(CardFunction.Recursion));

    // --- branches reachable only without the word the other branch needs ---

    [Fact]
    public void Cost_reduction_is_recognised_without_the_word_spell()
        // The second branch exists for this: the first requires the literal
        // "spell" within 40 characters, and a card can reduce costs without
        // ever using the word.
        => Assert.True(Classify("Artifacts you cast cost {1} less to cast.", "Artifact")
            .HasFlag(CardFunction.CostReduction));

    [Fact]
    public void A_mass_draw_is_a_wheel_without_saying_each_player()
        // Windfall's shape, stated on its own: the "greatest number" branch is
        // separate because the card never says "each player ... draws".
        => Assert.True(Classify(
            "Draw cards equal to the greatest number of cards in any player's hand.",
            "Sorcery").HasFlag(CardFunction.WheelEffect));

    // --- null input ---

    [Theory]
    [InlineData(null, null)]
    [InlineData("Artifact", null)]
    [InlineData(null, "{T}: Add {C}.")]
    public void A_card_the_index_could_not_read_is_classified_without_throwing(
        string? typeLine, string? oracle)
        => CardFunctions.Classify(typeLine, oracle, null);

    // --- entering tapped: the conditions that excuse it ---

    [Theory]
    // Real land cycles, and each must escape the penalty. Both conditions sit in
    // the same sentence as the phrase, which is the only place the check looks.
    [InlineData("This land enters tapped unless you control a Mountain.")]            // check land
    [InlineData("This land enters tapped unless you control two or fewer other lands.")] // fast land
    [InlineData("As this land enters, you may pay 2 life. If you don't, it enters tapped.")] // shock
    public void A_conditional_tapland_is_not_flagged_as_entering_tapped(string oracle)
        => Assert.False(CardFunctions.Classify("Land", oracle, 0m)
            .HasFlag(CardFunction.EntersTapped),
            $"'{oracle}' names a condition, so the land does not always enter tapped");

    [Fact]
    public void A_condition_in_a_neighbouring_sentence_does_not_excuse_a_tapland()
    {
        // The deliberate half of the sentence rule, and the reason it exists: an
        // unconditional tapland that happens to mention a condition elsewhere
        // still always enters tapped. Written after two invented wordings were
        // asserted the other way round and the code was right.
        Assert.True(CardFunctions.Classify(
            "Land",
            "You may pay 3 life. This land enters tapped.",
            0m).HasFlag(CardFunction.EntersTapped));
    }

    [Theory]
    // Both phrasings of the unconditional case — the wording changed in 2024 and
    // older cards still print the long form.
    [InlineData("This land enters tapped.")]
    [InlineData("This land enters the battlefield tapped.")]
    public void An_unconditional_tapland_is_flagged(string oracle)
        => Assert.True(CardFunctions.Classify("Land", oracle, 0m)
            .HasFlag(CardFunction.EntersTapped));

    // Three branches of ConditionalTapPattern — "you may pay", "if you do" and
    // "choose not to" — are not reachable, and their mutants stay alive by
    // design rather than by neglect. The check reads only the sentence holding
    // "enters tapped", and no printed card puts those phrases in that sentence:
    // a shock land says "If you don't, it enters tapped", a check land and a
    // fast land both say "unless". Naming them here is the exemption rule 02
    // asks for; a case invented to reach them would assert against the sentence
    // rule the two tests above exist to protect.
}
