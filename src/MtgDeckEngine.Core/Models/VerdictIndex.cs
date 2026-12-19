namespace MtgDeckEngine.Core.Models;

/// <summary>Where a candidate stands after review, in ranking order.</summary>
public enum CandidateStanding
{
    /// <summary>Reviewed and found not to work in this deck. Dropped.</summary>
    Rejected = 0,

    /// <summary>Reviewed, with a reservation. Ranks below unreviewed cards.</summary>
    Doubtful = 1,

    /// <summary>Nobody reviewed it. The scorer's opinion stands alone.</summary>
    Unknown = 2,

    /// <summary>Reviewed against this deck's cards and confirmed.</summary>
    Confirmed = 3,
}

/// <summary>
/// Applies checked verdicts to a shortlist the scorer produced.
///
/// The scorer compares a card against the card leaving the slot; it has no way
/// to ask whether <i>this</i> deck meets the card's conditions. On a real Xyris
/// list it ranked Transformative Commons first for a dual land — correctly, on
/// everything it can see — while the deck ran zero planeswalkers, so the card
/// enters tapped every single time. A verdict carries exactly that reading
/// back.
///
/// Two invariants, both load-bearing:
///
/// <list type="bullet">
/// <item>Only verdicts that <b>passed</b> <see cref="VerdictValidator"/> are
/// built into an index. A verdict whose quote was not in the card cannot move a
/// ranking — otherwise an invented citation would decide a deck, which is the
/// one outcome the evidence check exists to prevent.</item>
/// <item>A rejection is <b>reported, never silent</b>. Dropping a candidate
/// without saying so leaves the pilot comparing a shortlist against a previous
/// run and finding cards missing with no reason attached.</item>
/// </list>
/// </summary>
public sealed class VerdictIndex
{
    private readonly Dictionary<string, (CandidateStanding Standing, string Reason)> _byCard;

    private VerdictIndex(Dictionary<string, (CandidateStanding, string)> byCard) => _byCard = byCard;

    /// <summary>An index that changes nothing, for a request that sent no verdicts.</summary>
    public static VerdictIndex Empty { get; } = new([]);

    public bool IsEmpty => _byCard.Count == 0;

    /// <summary>
    /// Build from a checked result, reading <see cref="VerificationResult.Accepted"/>
    /// only. Taking the raw verdicts here instead would quietly undo the check.
    /// </summary>
    public static VerdictIndex FromChecked(VerificationResult result)
    {
        var byCard = new Dictionary<string, (CandidateStanding, string)>(
            StringComparer.OrdinalIgnoreCase);

        foreach (var v in result.Accepted)
        {
            var standing = v.Verdict.ToLowerInvariant() switch
            {
                "keep"   => CandidateStanding.Confirmed,
                "reject" => CandidateStanding.Rejected,
                _        => CandidateStanding.Doubtful,
            };
            byCard[v.Card] = (standing, Explain(v, standing));
        }

        return new VerdictIndex(byCard);
    }

    public CandidateStanding StandingOf(string card)
        => _byCard.TryGetValue(card, out var e) ? e.Standing : CandidateStanding.Unknown;

    /// <summary>The reason to show beside the card, or null when unreviewed.</summary>
    public string? ReasonFor(string card)
        => _byCard.TryGetValue(card, out var e) ? e.Reason : null;

    /// <summary>
    /// Split a scored shortlist into what survives and what was rejected.
    ///
    /// Rejection and doubt travel across slots; confirmation does not, and the
    /// asymmetry is the whole of the ordering rule.
    ///
    /// A verdict answers "does this card work in this deck", which for the
    /// negative directions is independent of the slot — Fungal Reaches needs
    /// turns of storage counters whichever land it would replace. The positive
    /// direction is not: a keep says the card is sound, not that it beats every
    /// other candidate for every cut. Promoting on it reordered shortlists it
    /// was never asked about, and the first live run showed exactly that —
    /// Breeding Pool (G/U) and Time Reversal (not a land at all) jumped to the
    /// top of the Taiga and Volcanic Island shortlists because they had been
    /// confirmed for a different slot.
    ///
    /// So only <see cref="CandidateStanding.Doubtful"/> moves a card, and only
    /// downward. Demotion cannot put a card where the scorer never ranked it;
    /// promotion can. A confirmation is carried as a note instead, which is what
    /// it was: a reader's reason, not a new score.
    /// </summary>
    public (List<T> Kept, List<RejectedCandidate> Rejected) Partition<T>(
        IEnumerable<T> candidates, Func<T, string> name, Func<T, double> score)
    {
        var kept = new List<T>();
        var rejected = new List<RejectedCandidate>();

        foreach (var c in candidates)
        {
            var cardName = name(c);
            if (StandingOf(cardName) == CandidateStanding.Rejected)
                rejected.Add(new RejectedCandidate(cardName, ReasonFor(cardName) ?? "rejected on review"));
            else
                kept.Add(c);
        }

        kept.Sort((a, b) =>
        {
            var byStanding = SortRank(name(b)).CompareTo(SortRank(name(a)));
            return byStanding != 0 ? byStanding : score(b).CompareTo(score(a));
        });

        return (kept, rejected);
    }

    /// <summary>
    /// Where a card sorts: doubt sinks it, and a confirmation leaves it exactly
    /// where the scorer put it. Deliberately coarser than
    /// <see cref="CandidateStanding"/>, which still reports the real standing.
    /// </summary>
    private int SortRank(string card)
        => StandingOf(card) == CandidateStanding.Doubtful ? 0 : 1;

    /// <summary>
    /// The verdict's own fields as a sentence, ending in the quote it rests on.
    ///
    /// The quote is included because it is the part that was checked — a reader
    /// should see the same evidence the validator saw, not a summary of it.
    /// </summary>
    private static string Explain(CandidateVerdict v, CandidateStanding standing)
    {
        var reasons = new List<string>();

        if (!v.ProducesManaInThisDeck && LooksLikeMana(v.EvidenceFromOracleText))
            reasons.Add("produces no usable mana in this deck");
        if (v.CastableByTurn is null)
            reasons.Add("this deck cannot deploy it");
        else if (v.CastableByTurn > 5)
            reasons.Add($"not deployable before turn {v.CastableByTurn}");
        if (!string.IsNullOrWhiteSpace(v.DuplicatesExistingRole))
            reasons.Add($"duplicates a role the deck already covers ({v.DuplicatesExistingRole})");
        foreach (var missing in v.RequiresMissingEnabler)
            if (!string.IsNullOrWhiteSpace(missing))
                reasons.Add($"needs {missing}");

        var lead = standing switch
        {
            CandidateStanding.Rejected  => "rejected on review",
            CandidateStanding.Doubtful  => "flagged on review",
            _                           => "confirmed on review",
        };

        var body = reasons.Count > 0 ? $"{lead}: {string.Join("; ", reasons)}" : lead;
        return $"{body} — “{v.EvidenceFromOracleText.Trim()}”";
    }

    /// <summary>
    /// Whether "produces no mana" is worth saying about this card at all. On a
    /// card that was never a mana source the answer is trivially false and
    /// printing it reads as a finding.
    /// </summary>
    private static bool LooksLikeMana(string? evidence)
        => evidence is not null
        && (evidence.Contains("add ", StringComparison.OrdinalIgnoreCase)
         || evidence.Contains("mana", StringComparison.OrdinalIgnoreCase));
}

/// <summary>A candidate a review removed, and the evidence that removed it.</summary>
public sealed record RejectedCandidate(string Card, string Reason);

/// <summary>
/// Puts a review's reason onto a candidate, beside the scorer's own rationale.
///
/// An extension rather than a member of <see cref="VerdictIndex"/> so the index
/// stays ignorant of any one consumer's result shape — it ranks names and
/// scores, and both the forced swaps and the general upgrades reuse it.
/// </summary>
public static class VerdictIndexExtensions
{
    public static Interfaces.SwapCandidate Annotate(
        this VerdictIndex verdicts, Interfaces.SwapCandidate candidate)
        => verdicts.ReasonFor(candidate.Name) is { } reason
            ? candidate with { Rationale = [.. candidate.Rationale, reason] }
            : candidate;
}
