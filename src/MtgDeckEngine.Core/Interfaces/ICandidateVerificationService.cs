using MtgDeckEngine.Core.Models;

namespace MtgDeckEngine.Core.Interfaces;

/// <param name="DeckList">The list the candidates would go into.</param>
/// <param name="Candidates">Cards to be ruled on, usually an upgrade shortlist.</param>
public sealed record VerifyCandidatesRequest(
    string DeckList,
    IReadOnlyList<string> Candidates,
    string? CommanderSlug = null);

/// <summary>A block to paste somewhere a model can read it, and what it covers.</summary>
/// <param name="Prompt">The text to paste.</param>
/// <param name="Candidates">Candidates the prompt asks about, resolved.</param>
/// <param name="UnresolvedCandidates">
/// Candidates no card index knew. Left out of the prompt, because asking about
/// a card whose text we cannot quote makes the evidence check meaningless.
/// </param>
public sealed record CandidateVerificationPrompt(
    string Prompt,
    IReadOnlyList<string> Candidates,
    IReadOnlyList<string> UnresolvedCandidates);

/// <param name="DeckList">The same list the prompt was built from.</param>
/// <param name="Candidates">The same candidates.</param>
/// <param name="VerdictsJson">The JSON answer, exactly as returned.</param>
/// <param name="SavedDeckId">
/// A saved deck to store the surviving verdicts against. Only the ones that
/// passed the evidence check are written: persisting a failed verdict would
/// launder it, since the next load has no record that its quote was never in
/// the card.
/// </param>
public sealed record ApplyVerdictsRequest(
    string DeckList,
    IReadOnlyList<string> Candidates,
    string VerdictsJson,
    string? CommanderSlug = null,
    string? SavedDeckId = null);

/// <summary>
/// Judgement about candidate cards, asked as a pasteable question and checked
/// on the way back in.
///
/// Deliberately no network call to any model. The engine's job is to pose a
/// question whose answer is verifiable and then verify it; who answers — a
/// model in a browser tab, an API, a person reading the cards — is transport,
/// and swapping the transport changes nothing about the schema or the check.
/// </summary>
public interface ICandidateVerificationService
{
    Task<CandidateVerificationPrompt> BuildPromptAsync(
        VerifyCandidatesRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Parse an answer and check every verdict against the real oracle text.
    /// Throws nothing on a bad answer: malformed JSON and unquotable evidence
    /// are results, not exceptions.
    /// </summary>
    Task<VerificationResult> ApplyAsync(
        ApplyVerdictsRequest request, CancellationToken cancellationToken = default);
}
