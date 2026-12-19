using MtgDeckEngine.Core.Brackets;
using MtgDeckEngine.Core.Models;

namespace MtgDeckEngine.Core.Interfaces;

/// <param name="DeckList">The list as text, in any exporter's format.</param>
/// <param name="Primer">
/// The written primer, as markdown. Optional: a deck with no primer still gets
/// its card list and every combo Commander Spellbook finds, which is the part
/// that needs no author.
/// </param>
/// <param name="CommanderSlug">
/// Overrides the commander parsed from the list, for the common case of an
/// export with no command-zone section.
/// </param>
public sealed record DeckPrimerRequest(
    string DeckList,
    string? Primer = null,
    string? CommanderSlug = null);

/// <summary>A card in the deck, with everything the view needs to render it.</summary>
public sealed record PrimerCard(
    string Name,
    string? OracleId,
    int Quantity,
    bool IsCommander,
    decimal? PriceEur,
    decimal? ManaValue,
    string? TypeLine,
    string? OracleText,
    string? ImageUrl,
    CardRole Role,
    bool IsGameChanger,
    GameChangerCategory? GameChangerCategory,
    bool IsReserved,
    /// <summary>
    /// Ids of the combos this card is part of. The whole point of the view:
    /// clicking a card lights up the lines that use it, and this is the edge
    /// that makes that possible without the client re-doing the name matching.
    /// </summary>
    IReadOnlyList<string> ComboIds);

public enum ComboSource
{
    /// <summary>A line the primer's author wrote.</summary>
    Primer,
    /// <summary>A pair Commander Spellbook found in the list.</summary>
    Spellbook,
}

/// <summary>
/// A combo, from either source.
///
/// Both are kept, and neither subsumes the other. Spellbook knows pairs that go
/// infinite and finds ones the author never noticed; the author knows the lines
/// that need judgement to state — "Metalworker producing at least 3 + Voltaic
/// Construct" is not a card pair, it is a plan. Showing only the database makes
/// the deck look simpler than it is; showing only the primer misses what the
/// list can do by accident.
/// </summary>
public sealed record PrimerCombo(
    string Id,
    ComboSource Source,
    IReadOnlyList<string> Pieces,
    /// <summary>The line as written, for a primer combo; a joined piece list otherwise.</summary>
    string Text,
    /// <summary>The primer section this line came from, when it came from one.</summary>
    string? Section,
    /// <summary>
    /// Pieces the line names that the deck no longer has.
    ///
    /// Without this a three-card line whose third card was cut renders as a
    /// two-card combo and reads as though it still works. The line is not a
    /// combo any more; it is a combo the deck used to have.
    /// </summary>
    IReadOnlyList<string> MissingPieces,
    /// <summary>
    /// How to execute it, step by step. Only Spellbook supplies these; a line a
    /// human wrote is already prose and carries its own explanation.
    ///
    /// Worth more than the piece list: the pieces say a combo exists, the steps
    /// say which ability to activate in which order, which is the part that is
    /// not obvious from reading three cards. They also surface costs the piece
    /// list hides — a loop that nets one mana a turn and one that nets six look
    /// identical until you read them.
    /// </summary>
    IReadOnlyList<string> Steps,
    /// <summary>
    /// Conditions the steps assume — summoning sickness, a card in hand, a
    /// permanent already on the battlefield. The usual reason a combo that
    /// "exists" cannot be executed this turn.
    /// </summary>
    string? Prerequisites);

/// <summary>
/// A combo the deck is one card short of, and the card it is short of.
///
/// The half a combo database is uniquely good for. "This deck has two infinite
/// mana lines" is a fact about the present; "this one card would add four more"
/// is the one a builder acts on.
/// </summary>
public sealed record ComboNearMiss(
    string Id,
    IReadOnlyList<string> Pieces,
    IReadOnlyList<string> MissingCards,
    IReadOnlyList<string> Produces,
    IReadOnlyList<string> Steps,
    string? Prerequisites);

public sealed record DeckPrimerView(
    string? CommanderName,
    string? CommanderSlug,
    int CardCount,
    decimal TotalPriceEur,
    IReadOnlyList<PrimerCard> Cards,
    IReadOnlyList<PrimerSection> Sections,
    IReadOnlyList<PrimerCombo> Combos,
    /// <summary>
    /// Combos one card away, best-covered card first. Empty when Commander
    /// Spellbook could not be reached — this enriches the view and must never
    /// fail it.
    /// </summary>
    IReadOnlyList<ComboNearMiss> NearMisses,
    /// <summary>Lines of the list no card index could resolve.</summary>
    IReadOnlyList<string> UnresolvedCards,
    /// <summary>
    /// Cards the primer names that the deck no longer contains — the primer
    /// describing a list that has moved on without it.
    /// </summary>
    IReadOnlyList<string> PrimerOrphans,
    DeckBracket? Bracket);

/// <summary>
/// Turns a decklist plus an optional written primer into something navigable:
/// the cards, the combos, and the link between them.
///
/// Generic by construction — nothing here knows about any particular deck. The
/// combos come from the primer's own lines and from Commander Spellbook, and the
/// card-to-combo edges come from matching names, so a deck built next week gets
/// the same view with no code change.
/// </summary>
public interface IDeckPrimerService
{
    Task<DeckPrimerView> BuildAsync(DeckPrimerRequest request, CancellationToken cancellationToken = default);
}
