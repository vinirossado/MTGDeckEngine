using MtgDeckEngine.Core.Models;
using Xunit;

namespace MtgDeckEngine.UnitTests;

public class CardFunctionTests
{
    // ---- mana output is net of the activation cost ----

    [Theory]
    // Gross output, nothing to pay: the straightforward cases.
    [InlineData("{T}: Add {C}{C}{C}.", 3)]                              // Mishra's Workshop
    [InlineData("{T}: Add {C}{C}.", 2)]                                 // Mana Crypt
    [InlineData("{T}: Add three mana of any one color.", 3)]            // Gilded Lotus
    [InlineData("{T}: Add {C}.", 1)]
    // Netted against a generic cost.
    [InlineData("{3}, {T}: Add {C}{C}{C}.", 0)]
    [InlineData("{1}, {T}, Sacrifice this artifact: Add two mana of any one color.", 1)]
    [InlineData("{2}, {T}: Add one mana of any color.", 0)]
    // No mana at all.
    [InlineData("Draw a card.", 0)]
    [InlineData("", 0)]
    [InlineData(null, 0)]
    public void Mana_output_is_net_of_the_activation_cost(string? oracle, int expected)
        => Assert.Equal(expected, CardFunctions.ManaOutput(oracle));

    [Fact]
    public void A_fixer_that_nets_nothing_is_not_acceleration()
    {
        // Cascading Cataracts. Reading only the output side made this the
        // top-ranked replacement for Mishra's Workshop in the whole card pool,
        // because five is larger than three — while it nets nothing at all.
        const string cataracts =
            "Indestructible\n{T}: Add {C}.\n{5}, {T}: Add five mana in any combination of colors.";

        // The profitable ability is the plain "{T}: Add {C}", worth 1.
        Assert.Equal(1, CardFunctions.ManaOutput(cataracts));
    }

    [Fact]
    public void Each_ability_nets_against_its_own_cost_not_another()
    {
        // Grim Monolith's untap cost sits on a separate line and must not be
        // charged against the mana ability above it.
        const string monolith = "{T}: Add {C}{C}{C}.\n{4}: Untap this artifact.";

        Assert.Equal(3, CardFunctions.ManaOutput(monolith));
    }

    [Fact]
    public void The_best_ability_wins_when_a_card_has_several()
    {
        const string text = "{T}: Add {C}.\n{T}, Sacrifice this artifact: Add {C}{C}{C}{C}.";

        Assert.Equal(4, CardFunctions.ManaOutput(text));
    }

    // ---- labels ----

    [Fact]
    public void A_land_is_free_to_deploy()
        => Assert.True(CardFunctions
            .Classify("Land", "{T}: Add {C}.", manaValue: 0)
            .HasFlag(CardFunction.FreeToDeploy));

    [Fact]
    public void A_suspended_rock_is_free_to_deploy_despite_its_mana_value()
    {
        // Lotus Bloom has mana value 0 but Sol Talisman does not; suspend is what
        // makes both of them cost nothing on the turn they are played.
        var f = CardFunctions.Classify(
            "Artifact", "Suspend 3—{1}\n{T}, Sacrifice this artifact: Add three mana.", manaValue: 3);

        Assert.True(f.HasFlag(CardFunction.FreeToDeploy));
    }

    [Fact]
    public void A_three_mana_rock_is_not_free_to_deploy()
        => Assert.False(CardFunctions
            .Classify("Artifact", "{T}: Add {C}{C}{C}.", manaValue: 3)
            .HasFlag(CardFunction.FreeToDeploy));

    [Theory]
    [InlineData("Artifact spells you cast cost {1} less to cast.", CardFunction.CostReduction)]
    [InlineData("Creature spells cost {1} more to cast.", CardFunction.Stax)]
    [InlineData("Search your library for a land card.", CardFunction.Tutor)]
    [InlineData("Return target artifact card from your graveyard to the battlefield.", CardFunction.Recursion)]
    [InlineData("{T}, Sacrifice a creature: Add {C}.", CardFunction.SacrificeOutlet)]
    [InlineData("You may untap target artifact.", CardFunction.Untapper)]
    [InlineData("Whenever an artifact you control enters, draw a card.", CardFunction.ArtifactMatters)]
    [InlineData("Put a +1/+1 counter on target creature.", CardFunction.CounterMatters)]
    [InlineData("Destroy target creature.", CardFunction.Interaction)]
    public void Recognises_each_label(string oracle, CardFunction expected)
        => Assert.True(CardFunctions.Classify("Artifact", oracle, 2).HasFlag(expected));

    // ---- the labels a card does NOT get ----

    [Fact]
    public void A_card_whose_text_says_nothing_gets_no_labels_at_all()
    {
        // The invalid partition for every pattern at once, and the single
        // highest-yield case in this file. Each label is a regex; a regex
        // reduced to the empty string matches everything, so any pattern that
        // loses its body starts labelling every card. `HasFlag` cannot see
        // that — only asking for the exact set can.
        Assert.Equal(CardFunction.None,
            CardFunctions.Classify("Creature — Bear", "", 2m));
    }

    [Theory]
    // Exact label sets, not HasFlag. Each card is chosen to sit in as few
    // categories as possible so a spurious label shows up as a failure.
    [InlineData("Artifact", "{T}: Add {C}{C}.", 1,
        CardFunction.ManaProduction)]
    [InlineData("Sorcery", "Draw two cards.", 3,
        CardFunction.CardAdvantage)]
    [InlineData("Sorcery", "Search your library for a card, then shuffle.", 2,
        CardFunction.Tutor)]
    [InlineData("Instant", "Counter target spell.", 2,
        CardFunction.Interaction)]
    [InlineData("Artifact", "{1}, {T}: Untap target permanent.", 1,
        CardFunction.Untapper)]
    [InlineData("Sorcery", "Return target creature card from your graveyard to the battlefield.", 3,
        CardFunction.Recursion)]
    [InlineData("Enchantment", "Players can't untap more than two lands during their untap steps.", 4,
        CardFunction.Stax)]
    [InlineData("Sorcery", "Put a +1/+1 counter on target creature.", 1,
        CardFunction.CounterMatters)]
    // two labels, both earned
    [InlineData("Artifact", "Sacrifice a creature: Add {C}{C}.", 3,
        CardFunction.ManaProduction | CardFunction.SacrificeOutlet)]
    [InlineData("Sorcery", "Each player discards their hand, then draws seven cards.", 3,
        CardFunction.CardAdvantage | CardFunction.WheelEffect)]
    public void A_cards_labels_are_exactly_these(
        string typeLine, string oracle, int manaValue, CardFunction expected)
        => Assert.Equal(expected, CardFunctions.Classify(typeLine, oracle, manaValue));

    [Theory]
    // Free to deploy has three independent routes, so `||` must stay `||`: with
    // `&&` a card needs to be a land AND cost nothing AND be suspended, which
    // no card is.
    [InlineData("Land — Forest", "{T}: Add {G}.", null)]          // the type line alone
    [InlineData("Artifact", "{T}, Sacrifice this artifact: Add one mana of any color.", 0)]
    [InlineData("Artifact", "Suspend 3—{1}\n{T}: Add {C}{C}.", 3)]
    public void Each_route_to_free_to_deploy_works_on_its_own(
        string typeLine, string oracle, int? manaValue)
        => Assert.True(CardFunctions
            .Classify(typeLine, oracle, manaValue)
            .HasFlag(CardFunction.FreeToDeploy));

    [Theory]
    // The boundary on the mana-production guard: the flag is set when a card
    // nets at least one mana, and a fixer that nets zero is not acceleration.
    [InlineData("{5}, {T}: Add five mana in any combination of colors.", false)]
    [InlineData("{4}, {T}: Add five mana in any combination of colors.", true)]
    public void Only_a_card_that_nets_mana_is_labelled_as_producing_it(
        string oracle, bool produces)
        => Assert.Equal(produces, CardFunctions
            .Classify("Land", oracle, 0m)
            .HasFlag(CardFunction.ManaProduction));

    // ---- describe ----

    [Fact]
    public void Describe_lists_only_the_labels_a_card_has()
        => Assert.Equal(["ManaProduction"], CardFunctions.Describe(CardFunction.ManaProduction));

    [Fact]
    public void Describe_of_nothing_is_empty()
        => Assert.Empty(CardFunctions.Describe(CardFunction.None));

    [Fact]
    public void Describe_names_every_label_of_a_card_with_several()
        => Assert.Equal(
            ["ManaProduction", "Tutor"],
            CardFunctions.Describe(CardFunction.ManaProduction | CardFunction.Tutor));

    // ---- similarity ----

    [Fact]
    public void Similarity_of_identical_label_sets_is_one()
    {
        var f = CardFunction.ManaProduction | CardFunction.FreeToDeploy;
        Assert.Equal(1.0, CardFunctions.Similarity(f, f));
    }

    [Fact]
    public void Similarity_with_no_labels_either_side_is_zero()
    {
        // The honest answer for a card whose text could not be read — not 1,
        // which an "empty sets are identical" reading would give and which would
        // rank every unreadable card as a perfect match for every other.
        Assert.Equal(0, CardFunctions.Similarity(CardFunction.None, CardFunction.None));
    }

    [Fact]
    public void Similarity_is_shared_over_union()
    {
        var a = CardFunction.ManaProduction | CardFunction.FreeToDeploy;
        var b = CardFunction.ManaProduction | CardFunction.Stax;

        // one shared, three in the union
        Assert.Equal(1.0 / 3.0, CardFunctions.Similarity(a, b), precision: 6);
    }
}
