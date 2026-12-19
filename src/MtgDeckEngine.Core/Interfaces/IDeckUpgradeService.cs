using MtgDeckEngine.Core.Brackets;
using MtgDeckEngine.Core.Models;

namespace MtgDeckEngine.Core.Interfaces;

/// <summary>What the caller wants done to an existing list.</summary>
/// <param name="DeckList">The list as text, in any exporter's format.</param>
/// <param name="CommanderSlug">
/// Overrides the commander parsed from the list. Needed when the pasted list has
/// no command-zone section, which most plain exports do not.
/// </param>
/// <param name="MaxCardPriceEur">
/// Cards at or above this price are proposed for replacement. Null means price is
/// not a reason to cut.
/// </param>
/// <param name="MaxBracket">Re-grade the result against this bracket cap.</param>
/// <param name="OnlySuggestPrintedAfter">
/// Restrict suggestions to cards first printed on or after this date — "what has
/// come out since my list stopped". Applied to the card's earliest printing
/// across all sets, never to the printing a price happens to come from.
/// </param>
/// <param name="SuggestionsPerCut">How many replacements to rank per cut card.</param>
/// <param name="Primer">
/// The deck's written primer, if it has one. Used as a protection list: a card
/// the primer names is doing a job the author chose it for, and proposing to cut
/// it on a generic fit score would be the engine overruling the pilot about
/// their own deck. What the primer does <i>not</i> name is where a general
/// upgrade can look.
/// </param>
/// <param name="GeneralUpgrades">
/// Also propose upgrades that are not forced by price or a ban — cards that fit
/// the deck's plan better than something it currently runs.
/// </param>
/// <param name="VerdictsJson">
/// Verdicts from a previous review of this deck's candidates, as returned by
/// whoever answered the question <c>POST /api/decks/verify-candidates</c> poses.
///
/// Closes the loop: without this the pilot reads the ranking and the review side
/// by side and reconciles them by hand. Every verdict is re-checked against the
/// real oracle text here — a caller cannot skip the evidence check by sending
/// verdicts straight to the ranker.
/// </param>
/// <param name="SavedDeckId">
/// A saved deck whose stored verdicts should also apply. This is what makes a
/// review cumulative: without it each call only knows the verdicts it was
/// handed, so answering twelve questions and then asking for a fresh plan
/// reinstated every card an earlier review had removed.
///
/// A verdict sent inline wins over a stored one about the same card — it is the
/// newer reading.
/// </param>
public sealed record DeckUpgradeRequest(
    string DeckList,
    string? CommanderSlug = null,
    decimal? MaxCardPriceEur = null,
    int? MaxBracket = null,
    DateOnly? OnlySuggestPrintedAfter = null,
    int SuggestionsPerCut = 4,
    string? Primer = null,
    int GeneralUpgrades = 0,
    string? VerdictsJson = null,
    string? SavedDeckId = null);

/// <summary>Everything known about one line of the submitted list.</summary>
public sealed record DeckCardFact(
    string Name,
    int Quantity,
    bool IsCommander,
    bool Resolved,
    decimal? PriceEur = null,
    string? TypeLine = null,
    string? OracleText = null,
    decimal? ManaValue = null,
    DateOnly? FirstReleasedAt = null,
    CardRole Role = CardRole.Other,
    CardFunction Functions = CardFunction.None,
    bool IsCommanderBanned = false,
    bool IsGameChanger = false,
    GameChangerCategory? GameChangerCategory = null,
    bool IsReserved = false,
    /// <summary>Colour identity as WUBRG letters; for a land, what it taps for.</summary>
    IReadOnlyList<string>? ColorIdentity = null);

/// <summary>A card offered in place of one being cut.</summary>
public sealed record SwapCandidate(
    string Name,
    decimal? PriceEur,
    string? TypeLine,
    string? OracleText,
    DateOnly? FirstReleasedAt,
    bool IsGameChanger,
    GameChangerCategory? GameChangerCategory,
    int ManaOutput,
    double Score,
    IReadOnlyList<string> Rationale);

/// <summary>Why a card is leaving, and what could take its slot.</summary>
public sealed record CardSwap(
    DeckCardFact Out,
    string Reason,
    IReadOnlyList<SwapCandidate> In);

public sealed record DeckUpgradePlan(
    string? CommanderName,
    string? CommanderSlug,
    int CardCount,
    decimal TotalPriceEur,
    int PricedCardCount,
    /// <summary>
    /// Lines no card index could resolve. Surfaced rather than dropped: a
    /// misspelling and a card the index has never heard of look identical from
    /// inside, and silently omitting either understates the deck's price.
    /// </summary>
    IReadOnlyList<DeckCardFact> Unresolved,
    /// <summary>Cards banned in Commander. These are not optional cuts.</summary>
    IReadOnlyList<DeckCardFact> Banned,
    IReadOnlyList<CardSwap> Swaps,
    /// <summary>
    /// Changes nothing forces — cards the deck runs that something else would do
    /// better. Empty unless the request asked for them. Ordered worst-fitting
    /// first, so the first entry is the most defensible change.
    /// </summary>
    IReadOnlyList<CardSwap> GeneralUpgrades,
    /// <summary>
    /// Cards the primer names, and therefore cards no general upgrade will touch.
    /// </summary>
    IReadOnlyList<string> ProtectedByPrimer,
    /// <summary>
    /// Cards the primer names that the deck no longer contains. A primer and the
    /// list it describes drift apart silently — a combo line keeps naming a cut
    /// card and reads exactly as it always did.
    /// </summary>
    IReadOnlyList<string> PrimerOrphans,
    DeckBracket? BracketBefore,
    DeckBracket? BracketAfter,
    decimal SavedEur,
    /// <summary>
    /// Candidates a review removed from the shortlists, with the oracle text
    /// that removed them. Reported rather than silently dropped: a shortlist
    /// that shrinks between runs with no reason attached is worse than one that
    /// never filtered.
    /// </summary>
    IReadOnlyList<RejectedCandidate> RejectedOnReview,
    /// <summary>
    /// Verdicts that failed the evidence check and therefore changed nothing,
    /// each with what was wrong with it. A discarded verdict is the single most
    /// useful thing to see — it is a confident claim that turned out to rest on
    /// text the card does not contain.
    /// </summary>
    IReadOnlyList<string> DiscardedVerdicts,
    /// <summary>
    /// Caveats that apply to the whole plan — a commander with no tournament
    /// data, an EDHREC profile describing a different archetype, a price
    /// snapshot's age. Read them before the swaps.
    /// </summary>
    IReadOnlyList<string> Notes);

/// <summary>
/// Takes a decklist someone already plays and proposes changes to it, as opposed
/// to building 99 cards from a commander slug.
///
/// These are different problems and the engine only solved the second one. A
/// list that exists carries constraints a fresh build does not: its archetype is
/// already chosen, the pilot already owns the cards, and the useful output is a
/// diff rather than a deck. Scoring a candidate therefore keys on how closely it
/// matches the card leaving the slot, not on how good it is in the abstract.
/// </summary>
public interface IDeckUpgradeService
{
    Task<DeckUpgradePlan> PlanAsync(DeckUpgradeRequest request, CancellationToken cancellationToken = default);
}
