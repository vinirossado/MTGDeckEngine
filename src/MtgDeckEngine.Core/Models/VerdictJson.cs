using System.Text.Json;

namespace MtgDeckEngine.Core.Models;

/// <summary>
/// Reads a verdict array out of whatever a chat interface wrapped it in.
///
/// Shared by every caller that accepts an answer, because they all receive the
/// same thing: a fenced code block, a <c>verdicts</c> object around the array,
/// or prose either side of it.
/// </summary>
public static class VerdictJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// A malformed answer yields no verdicts rather than an exception: "nothing
    /// could be read" is a result the caller must see and act on, and throwing
    /// would make an unparseable answer indistinguishable from a failed request.
    /// </summary>
    public static IReadOnlyList<CandidateVerdict> Parse(string? json)
    {
        var text = Unfence(json ?? "");
        var start = text.IndexOfAny(['[', '{']);
        if (start < 0) return [];
        text = text[start..];

        try
        {
            // TryParseValue rather than Parse: it reads the first JSON value and
            // leaves whatever follows alone. Parse rejects trailing content, so a
            // reply that ends with a sentence after the array — the commonest
            // shape a chat reply actually has — was read as unparseable and
            // discarded every verdict in it.
            var reader = new Utf8JsonReader(
                System.Text.Encoding.UTF8.GetBytes(text),
                new JsonReaderOptions
                {
                    AllowTrailingCommas = true,
                    CommentHandling = JsonCommentHandling.Skip,
                });

            if (!JsonDocument.TryParseValue(ref reader, out var parsed)) return [];
            using var doc = parsed;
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
            return root.Deserialize<List<CandidateVerdict>>(Options) ?? [];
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
}
