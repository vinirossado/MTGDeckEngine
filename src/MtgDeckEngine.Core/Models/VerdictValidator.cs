using System.Text;

namespace MtgDeckEngine.Core.Models;

/// <summary>
/// Checks answers about candidate cards against the cards themselves.
///
/// The premise is that a confident wrong answer is the normal failure mode, not
/// the exception — a reader of card text, human or model, will assert that Mox
/// Amber makes mana in a colourless deck, and say it plainly. Nothing here tries
/// to prevent that. It makes it <i>detectable</i>: a verdict must quote the
/// oracle text it relies on, and a quote that does not appear in the real text
/// disqualifies the verdict before it can influence a decision.
///
/// That is rule 03 applied to an answer from outside the system — a claim
/// without its evidence column is a hypothesis, and a hypothesis does not
/// decide what goes in a deck.
/// </summary>
public static class VerdictValidator
{
    private static readonly string[] AllowedVerdicts = ["keep", "reject", "unsure"];

    /// <summary>
    /// Shortest quote worth accepting. A two-word fragment appears in half the
    /// cards ever printed, so a short "quote" proves nothing while still looking
    /// like evidence.
    /// </summary>
    private const int MinEvidenceChars = 12;

    /// <param name="verdicts">The answers, as returned.</param>
    /// <param name="oracleByCard">
    /// The real oracle text for every card that was asked about. A card absent
    /// from this map was not asked about.
    /// </param>
    public static VerificationResult Check(
        IReadOnlyList<CandidateVerdict> verdicts,
        IReadOnlyDictionary<string, string?> oracleByCard)
    {
        var checks = new List<VerdictCheck>();
        var notAsked = new List<string>();
        var answered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var v in verdicts)
        {
            if (!oracleByCard.TryGetValue(v.Card, out var oracle))
            {
                notAsked.Add(v.Card);
                continue;
            }

            answered.Add(v.Card);
            var problems = Problems(v, oracle);
            checks.Add(new VerdictCheck(v, Accepted: problems.Count == 0, problems));
        }

        var unanswered = oracleByCard.Keys
            .Where(c => !answered.Contains(c))
            .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new VerificationResult(checks, unanswered, notAsked);
    }

    private static IReadOnlyList<string> Problems(CandidateVerdict v, string? oracle)
    {
        var problems = new List<string>();

        if (!AllowedVerdicts.Contains(v.Verdict, StringComparer.OrdinalIgnoreCase))
            problems.Add($"verdict '{v.Verdict}' is not one of keep/reject/unsure");

        var quote = (v.EvidenceFromOracleText ?? "").Trim();
        if (quote.Length == 0)
            problems.Add("no evidence quoted");
        else if (quote.Length < MinEvidenceChars)
            problems.Add($"evidence is too short to identify anything ({quote.Length} chars)");
        else if (string.IsNullOrWhiteSpace(oracle))
            problems.Add("the card has no oracle text, so nothing could have been quoted from it");
        else if (!Contains(oracle, quote))
            problems.Add($"evidence does not appear in {v.Card}'s oracle text: \"{Trim(quote)}\"");

        // A rejection with none of the four reasons filled in is an opinion
        // wearing the shape of a finding.
        if (string.Equals(v.Verdict, "reject", StringComparison.OrdinalIgnoreCase)
            && v.ProducesManaInThisDeck
            && v.CastableByTurn is not null
            && string.IsNullOrWhiteSpace(v.DuplicatesExistingRole)
            && v.RequiresMissingEnabler.Count == 0)
            problems.Add("rejected without stating which of the four conditions failed");

        if (v.CastableByTurn is int turn and (< 1 or > 20))
            problems.Add($"castableByTurn {turn} is outside any plausible game");

        return problems;
    }

    /// <summary>
    /// Whether the quote really appears in the text, comparing on content
    /// rather than typography.
    ///
    /// Both sides are flattened the same way: case, whitespace runs, and the
    /// quote characters a copy-paste turns into curly ones. Reminder text in
    /// parentheses stays — it is part of what the card says, and a quote drawn
    /// from it is still a quote.
    /// </summary>
    private static bool Contains(string oracle, string quote)
        => Normalize(oracle).Contains(Normalize(quote), StringComparison.Ordinal);

    private static string Normalize(string s)
    {
        var sb = new StringBuilder(s.Length);
        var lastWasSpace = true;

        foreach (var raw in s)
        {
            var ch = raw switch
            {
                '’' or '‘' => '\'',
                '“' or '”' => '"',
                '—' or '–' => '-',
                _ => char.ToLowerInvariant(raw),
            };

            if (char.IsWhiteSpace(ch))
            {
                if (!lastWasSpace) { sb.Append(' '); lastWasSpace = true; }
                continue;
            }
            sb.Append(ch);
            lastWasSpace = false;
        }

        return sb.ToString().Trim();
    }

    private static string Trim(string s) => s.Length <= 60 ? s : s[..57] + "...";
}
