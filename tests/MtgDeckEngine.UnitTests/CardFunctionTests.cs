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
