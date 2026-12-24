using MtgDeckEngine.Core.Brackets;
using MtgDeckEngine.Core.Models;

namespace MtgDeckEngine.Core.Interfaces;

/// <summary>Why a card you own cannot go in this deck.</summary>
public enum FitVerdict
{
    /// <summary>It has a slot. See <see cref="FittedCard.Replaces"/>.</summary>
    Fits,
    /// <summary>No card index resolved the name.</summary>
    Unresolved,
    /// <summary>Outside the commander's colour identity.</summary>
    OutOfColorIdentity,
    /// <summary>Banned in Commander.</summary>
    Banned,
    /// <summary>Not a real card — sticker sheet, attraction, art series.</summary>
    NotAPlayableCard,
    /// <summary>The deck already runs it.</summary>
    AlreadyInDeck,
    /// <summary>
    /// Every slot it could cover went to another card you own, and it had no
    /// second choice. A near miss, not a rejection.
    /// </summary>
    NoSlotLeft,
}

/// <param name="DeckList">
/// The list as text. May be empty when <paramref name="SavedDeckId"/> names a
/// saved deck, whose cards and primer are then used instead.
/// </param>
/// <param name="OwnedCards">The cards you already have, one name per entry.</param>
/// <param name="Primer">
/// Protects the cards it names from being proposed for replacement — the same
/// rule the upgrade planner uses. Read from the saved deck when one is given.
/// </param>
public sealed record DeckFitRequest(
    string DeckList,
    IReadOnlyList<string> OwnedCards,
    string? CommanderSlug = null,
    int? MaxBracket = null,
    string? Primer = null,
    string? SavedDeckId = null);

/// <param name="Replaces">The slot it would take — the deck card whose job it covers best.</param>
/// <param name="Coverage">
/// How much of that card's job it covers, on the upgrade scorer's scale.
///
/// It is <b>not</b> a claim that your card is better. The scorer measures
/// overlap in function, role, mana output, colours and curve; the card already
/// in the slot would score higher against itself than anything else can. Read
/// it as "this is where it goes", and judge the swap yourself.
/// </param>
/// <param name="DeckFit">
/// Function overlap with the deck as a whole, 0 to 1, independent of any slot.
/// This is the half that answers "does it belong here at all" — a card can
/// cover one slot well and still be foreign to the deck.
/// </param>
public sealed record FittedCard(
    DeckCardFact Card,
    DeckCardFact Replaces,
    double Coverage,
    double DeckFit,
    IReadOnlyList<string> Rationale);

public sealed record MisfitCard(string Name, FitVerdict Verdict, string Reason);

public sealed record DeckFitPlan(
    string? CommanderName,
    string? CommanderSlug,
    /// <summary>Best coverage first.</summary>
    IReadOnlyList<FittedCard> Fits,
    IReadOnlyList<MisfitCard> Misfits,
    /// <summary>
    /// What the owned cards bring within reach, ranked by combos completed.
    ///
    /// A second ordering beside <c>Fits</c>, not a correction of it: coverage
    /// answers "which slot", this answers "what does it turn on", and neither
    /// is the other's tiebreak. On the list that produced it the two disagreed
    /// at both ends.
    /// </summary>
    IReadOnlyList<ComboUnlock> Unlocks,
    decimal AddedPriceEur,
    decimal RemovedPriceEur,
    DeckBracket? BracketBefore,
    DeckBracket? BracketAfter,
    IReadOnlyList<string> ProtectedByPrimer,
    /// <summary>
    /// Deck cards held back from being cut because a combo runs through them,
    /// worst-to-lose first. Reported rather than silent: a shortlist that
    /// quietly refuses to touch a fifth of the deck is harder to trust than one
    /// that says which fifth and why.
    /// </summary>
    IReadOnlyList<ComboPiece> ProtectedAsComboPiece,
    IReadOnlyList<string> Notes);

public interface IDeckFitService
{
    Task<DeckFitPlan> FitAsync(DeckFitRequest request, CancellationToken cancellationToken = default);
}
