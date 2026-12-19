namespace MtgDeckEngine.Core.Models;

/// <summary>
/// One answer about one candidate card, in the shape the verification prompt
/// asks for.
///
/// Every field is a question the engine got wrong on a real list, and each is
/// checkable against the card's own text rather than taken on trust.
/// </summary>
/// <param name="Card">The candidate, named exactly as the prompt listed it.</param>
/// <param name="ProducesManaInThisDeck">
/// Whether it actually produces usable mana <i>in this deck</i>. Mox Amber taps
/// for "one mana of any color among legendary creatures and planeswalkers you
/// control" and produces nothing in a colourless list; Chrome Mox imprints a
/// coloured card and produces nothing when there are none.
/// </param>
/// <param name="CastableByTurn">
/// The earliest turn the deck can realistically deploy it, or null when it
/// cannot. Su-Chi Cave Guard unlocks twelve combos and costs eight.
/// </param>
/// <param name="DuplicatesExistingRole">
/// The role it merely adds a copy of, or null when it adds a new one. Toymaker
/// is a third animator; Su-Chi Cave Guard is a fourth dies-for-mana body.
/// </param>
/// <param name="RequiresMissingEnabler">
/// Conditions the deck does not meet. A fetchland needs basic lands; a shock
/// land does not.
/// </param>
/// <param name="Verdict">keep, reject, or unsure.</param>
/// <param name="EvidenceFromOracleText">
/// A verbatim span from the card's own oracle text supporting the answer.
///
/// This is the field that makes the rest trustworthy: the engine checks it
/// against the real text and discards the whole verdict when it does not
/// appear. A confident wrong answer is still wrong, but it stops being
/// invisible.
/// </param>
public sealed record CandidateVerdict(
    string Card,
    bool ProducesManaInThisDeck,
    int? CastableByTurn,
    string? DuplicatesExistingRole,
    IReadOnlyList<string> RequiresMissingEnabler,
    string Verdict,
    string EvidenceFromOracleText);

/// <summary>What the engine made of one verdict.</summary>
public sealed record VerdictCheck(
    CandidateVerdict Verdict,
    bool Accepted,
    /// <summary>Why it was rejected. Empty when accepted.</summary>
    IReadOnlyList<string> Problems);

public sealed record VerificationResult(
    IReadOnlyList<VerdictCheck> Checks,
    /// <summary>Candidates the answer never addressed.</summary>
    IReadOnlyList<string> Unanswered,
    /// <summary>
    /// Cards the answer ruled on that were never asked about — the clearest
    /// sign the responder drifted from the question.
    /// </summary>
    IReadOnlyList<string> NotAsked)
{
    public IReadOnlyList<CandidateVerdict> Accepted =>
        Checks.Where(c => c.Accepted).Select(c => c.Verdict).ToList();

    public IReadOnlyList<CandidateVerdict> Keep =>
        Accepted.Where(v => string.Equals(v.Verdict, "keep", StringComparison.OrdinalIgnoreCase))
            .ToList();
}
