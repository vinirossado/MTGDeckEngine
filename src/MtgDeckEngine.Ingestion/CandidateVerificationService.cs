using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using MtgDeckEngine.Core.Brackets;
using MtgDeckEngine.Core.Interfaces;
using MtgDeckEngine.Core.Models;
using MtgDeckEngine.Ingestion.Http;

namespace MtgDeckEngine.Ingestion;

/// <summary>
/// Builds the question and checks the answer. See
/// <see cref="ICandidateVerificationService"/> for why there is no model call
/// in here.
/// </summary>
public sealed class CandidateVerificationService(
    ScryfallBulkCache cache,
    ILogger<CandidateVerificationService> logger) : ICandidateVerificationService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<CandidateVerificationPrompt> BuildPromptAsync(
        VerifyCandidatesRequest request, CancellationToken cancellationToken = default)
    {
        await cache.EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);

        var deck = ResolveDeck(request.DeckList);
        var resolved = new List<(string Name, string? Oracle, string? TypeLine, decimal? Mv)>();
        var unresolved = new List<string>();

        foreach (var name in request.Candidates)
        {
            if (cache.TryGetByName(name, out var c) && c.OracleId is not null)
                resolved.Add((c.Name, c.OracleText, c.TypeLine, c.Cmc));
            else
                unresolved.Add(name);
        }

        logger.LogInformation(
            "Verification prompt: {Deck} deck cards, {Resolved} candidates, {Unresolved} unresolved",
            deck.Count, resolved.Count, unresolved.Count);

        return new CandidateVerificationPrompt(
            Compose(deck, resolved),
            resolved.Select(r => r.Name).ToList(),
            unresolved);
    }

    public async Task<VerificationResult> ApplyAsync(
        ApplyVerdictsRequest request, CancellationToken cancellationToken = default)
    {
        await cache.EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);

        var oracleByCard = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in request.Candidates)
            if (cache.TryGetByName(name, out var c))
                oracleByCard[c.Name] = c.OracleText;

        var verdicts = Parse(request.VerdictsJson);
        var result = VerdictValidator.Check(verdicts, oracleByCard);

        logger.LogInformation(
            "Verdicts: {Total} parsed, {Accepted} accepted, {Unanswered} unanswered, {NotAsked} off-topic",
            verdicts.Count, result.Accepted.Count, result.Unanswered.Count, result.NotAsked.Count);

        return result;
    }

    /// <summary>
    /// Read the answer, tolerating the wrappers a chat interface adds — a
    /// fenced code block, a `verdicts` object around the array, prose either
    /// side. A malformed answer yields no verdicts rather than an exception:
    /// "nothing could be read" is a result the caller should see, and every
    /// candidate then comes back as unanswered.
    /// </summary>
    private static IReadOnlyList<CandidateVerdict> Parse(string json)
    {
        var text = Unfence(json ?? "");
        var start = text.IndexOfAny(['[', '{']);
        if (start < 0) return [];
        text = text[start..];

        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;

            if (root.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in root.EnumerateObject())
                    if (prop.Value.ValueKind == JsonValueKind.Array)
                    {
                        root = prop.Value;
                        break;
                    }
            }

            if (root.ValueKind != JsonValueKind.Array) return [];

            return root.Deserialize<List<CandidateVerdict>>(Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string Unfence(string s)
    {
        var fence = s.IndexOf("```", StringComparison.Ordinal);
        if (fence < 0) return s;
        var afterOpen = s.IndexOf('\n', fence);
        if (afterOpen < 0) return s;
        var close = s.IndexOf("```", afterOpen, StringComparison.Ordinal);
        return close < 0 ? s[(afterOpen + 1)..] : s[(afterOpen + 1)..close];
    }

    // ---- the prompt ------------------------------------------------------

    private List<(string Name, string? Oracle, string? TypeLine)> ResolveDeck(string deckList)
    {
        var cards = new List<(string, string?, string?)>();
        foreach (var entry in DeckListParser.Parse(deckList))
            if (cache.TryGetByName(entry.Name, out var c))
                cards.Add((c.Name, c.OracleText, c.TypeLine));
        return cards;
    }

    /// <summary>
    /// The question, with every card's real text inline.
    ///
    /// The text is included rather than assumed known: the whole check is that
    /// the answer quotes from it, and a quote can only be verified against text
    /// both sides saw. It also removes the commonest failure of asking a model
    /// about cards — recalling an older wording.
    /// </summary>
    private static string Compose(
        IReadOnlyList<(string Name, string? Oracle, string? TypeLine)> deck,
        IReadOnlyList<(string Name, string? Oracle, string? TypeLine, decimal? Mv)> candidates)
    {
        var sb = new StringBuilder();

        sb.AppendLine("You are checking whether some candidate cards are worth adding to a");
        sb.AppendLine("Magic: the Gathering Commander deck. Answer only from the card text below.");
        sb.AppendLine();
        sb.AppendLine("Return a JSON array and nothing else. One object per candidate:");
        sb.AppendLine();
        sb.AppendLine("""
            [
              {
                "card": "<exactly as listed under CANDIDATES>",
                "producesManaInThisDeck": true | false,
                "castableByTurn": <int> | null,
                "duplicatesExistingRole": "<role>" | null,
                "requiresMissingEnabler": ["<condition the deck does not meet>"],
                "verdict": "keep" | "reject" | "unsure",
                "evidenceFromOracleText": "<a verbatim span from THIS card's text below>"
              }
            ]
            """);
        sb.AppendLine();
        sb.AppendLine("Rules:");
        sb.AppendLine("- evidenceFromOracleText must be copied character for character from the");
        sb.AppendLine("  candidate's own text below. An answer whose quote does not appear there");
        sb.AppendLine("  is discarded, so quote rather than paraphrase.");
        sb.AppendLine("- producesManaInThisDeck is about THIS deck. A card that taps for mana of a");
        sb.AppendLine("  colour the deck has no source of, or that needs a card type absent here,");
        sb.AppendLine("  produces nothing — answer false.");
        sb.AppendLine("- castableByTurn is the earliest turn this deck could realistically deploy");
        sb.AppendLine("  it given its mana. null if it could not.");
        sb.AppendLine("- duplicatesExistingRole names the job the deck already has covered, if any.");
        sb.AppendLine("- Use \"unsure\" freely. An unsure answer with an honest quote is worth more");
        sb.AppendLine("  than a confident one that has to be thrown away.");
        sb.AppendLine();

        sb.AppendLine("## THE DECK");
        sb.AppendLine();
        foreach (var (name, oracle, typeLine) in deck)
        {
            sb.Append("- ").Append(name);
            if (!string.IsNullOrWhiteSpace(typeLine)) sb.Append(" [").Append(typeLine).Append(']');
            sb.AppendLine();
            AppendOracle(sb, oracle, "    ");
        }
        sb.AppendLine();

        sb.AppendLine("## CANDIDATES");
        sb.AppendLine();
        foreach (var (name, oracle, typeLine, mv) in candidates)
        {
            sb.Append("### ").AppendLine(name);
            sb.Append(typeLine ?? "?").Append("  —  mana value ")
              .AppendLine(mv?.ToString("0", System.Globalization.CultureInfo.InvariantCulture) ?? "?");
            AppendOracle(sb, oracle, "  ");
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static void AppendOracle(StringBuilder sb, string? oracle, string indent)
    {
        if (string.IsNullOrWhiteSpace(oracle))
        {
            sb.Append(indent).AppendLine("(no rules text)");
            return;
        }
        foreach (var line in oracle.Split('\n'))
            sb.Append(indent).AppendLine(line);
    }
}
