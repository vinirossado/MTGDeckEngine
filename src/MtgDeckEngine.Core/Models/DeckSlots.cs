using MtgDeckEngine.Core.Interfaces;

namespace MtgDeckEngine.Core.Models;

/// <summary>Which slots a card may be considered for at all.</summary>
public static class DeckSlots
{
    /// <summary>
    /// The type line, not the role. <see cref="Brackets.CardRoleClassifier"/>
    /// calls a land that taps for mana <c>Ramp</c>, which is right for quotas
    /// and wrong here.
    /// </summary>
    public static bool IsLand(DeckCardFact f)
        => (f.TypeLine ?? "").Contains("Land", StringComparison.OrdinalIgnoreCase);

    public static bool IsBasicLand(DeckCardFact f)
        => (f.TypeLine ?? "").Contains("Basic Land", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A land may only take a land's slot, and a spell only a spell's.
    ///
    /// Not a scoring preference — a structural rule the scorer cannot express.
    /// It ranks on function, output and colours, so Lion's Eye Diamond and a
    /// Breeding Pool both read as "produces one mana, free to deploy" and the
    /// 1.5 role term loses to the 2.5 colour term plus the 2.0 output term.
    /// Taking that swap cuts the manabase by one land and the deck's land count
    /// is not something a shortlist should change behind the pilot's back.
    /// </summary>
    public static bool SameKind(DeckCardFact candidate, DeckCardFact slot)
        => IsLand(candidate) == IsLand(slot);
}
