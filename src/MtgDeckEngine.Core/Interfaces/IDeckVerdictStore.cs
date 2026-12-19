using MtgDeckEngine.Core.Models;

namespace MtgDeckEngine.Core.Interfaces;

/// <summary>
/// Keeps a deck's reviewed candidates with the deck.
///
/// Without this a verdict lives exactly as long as one HTTP call: answering
/// twelve questions about a list and then asking for a fresh plan reinstated
/// every card the review had thrown out, because the second request carried no
/// verdicts. Re-answering the same questions on every call is not a gate, it is
/// a chore, and a chore gets skipped.
///
/// Verdicts are <b>deck-scoped, never global</b>, for the same reason combos
/// are. Mox Amber taps for mana among legendary creatures you control: dead in a
/// colourless Omarthis list, live in a Xyris list with six legendary creatures.
/// The same card, the same quote, opposite answers — a verdict asserted about
/// the card itself would claim one of them everywhere.
/// </summary>
public interface IDeckVerdictStore
{
    /// <summary>
    /// Store verdicts for a saved deck, replacing any previous verdict about the
    /// same card. The latest reading of a card wins: an earlier one was made
    /// against an earlier list.
    ///
    /// Callers must pass only verdicts that <b>passed</b> the evidence check.
    /// Persisting an unchecked one would launder it — it would come back on the
    /// next load with nothing recording that its quote was never in the card.
    /// </summary>
    Task<int> SaveAsync(
        string deckId,
        IReadOnlyList<CandidateVerdict> accepted,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<CandidateVerdict>> LoadAsync(
        string deckId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Drop every verdict for a deck. Called when the deck itself is deleted —
    /// a verdict naming a deck that no longer exists is unreachable, and the
    /// node would sit in the graph forever.
    /// </summary>
    Task DeleteForDeckAsync(string deckId, CancellationToken cancellationToken = default);
}
