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
    /// <summary>
    /// Tolerances for the document parse.
    ///
    /// These must agree with <see cref="Options"/>, because the two run in
    /// sequence and the stricter one decides. Setting them only here looked
    /// right and did nothing: <c>TryParseValue</c> accepted a trailing comma,
    /// then <c>JsonElement.Deserialize</c> re-read the element under the
    /// serializer's own options and threw on the same comma. Mutation testing
    /// is what surfaced it — flipping <c>AllowTrailingCommas</c> to false
    /// changed no behaviour, which is the signature of an inert setting.
    /// </summary>
    private static readonly JsonReaderOptions ReaderOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        AllowTrailingCommas = ReaderOptions.AllowTrailingCommas,
        ReadCommentHandling = ReaderOptions.CommentHandling,
    };

    /// <summary>
    /// How many candidate starting positions to try before giving up. Bounds the
    /// work on a pathological payload: each attempt scans from its bracket to
    /// the end, so an answer made entirely of open brackets would otherwise be
    /// quadratic.
    /// </summary>
    private const int MaxStarts = 8;

    /// <summary>
    /// A malformed answer yields no verdicts rather than an exception: "nothing
    /// could be read" is a result the caller must see and act on, and throwing
    /// would make an unparseable answer indistinguishable from a failed request.
    /// </summary>
    public static IReadOnlyList<CandidateVerdict> Parse(string? json)
    {
        var text = json ?? "";

        // Try each position a JSON value could start at, not only the first.
        // Prose around an answer routinely contains a bracket — "[one per
        // candidate, as asked]" — and anchoring on the first one parses the
        // prose, fails, and discards an answer that was there all along.
        //
        // This replaced an explicit code-fence strip, which handled strictly
        // fewer cases: it only helped when the bracket-bearing prose sat before
        // a fence, and every branch inside it was unobservable because the
        // bracket scan already dealt with the inputs it was written for.
        for (int attempt = 0, from = 0; attempt < MaxStarts; attempt++)
        {
            var start = text.IndexOfAny(['[', '{'], from);
            if (start < 0) return [];

            if (ReadArray(text.AsSpan(start)) is { } verdicts) return verdicts;
            from = start + 1;
        }

        return [];
    }

    /// <summary>
    /// The first JSON value at the start of <paramref name="candidate"/>, as a
    /// verdict list, or null when it is not one.
    ///
    /// Reads with <see cref="JsonDocument.TryParseValue(ref Utf8JsonReader, out JsonDocument)"/>
    /// rather than <c>JsonDocument.Parse</c>, which rejects trailing content: a
    /// reply ending in a sentence after the array — the commonest shape a chat
    /// reply has — was read as unparseable and discarded every verdict in it.
    /// </summary>
    private static List<CandidateVerdict>? ReadArray(ReadOnlySpan<char> candidate)
    {
        try
        {
            var reader = new Utf8JsonReader(
                System.Text.Encoding.UTF8.GetBytes(candidate.ToString()), ReaderOptions);

            if (!JsonDocument.TryParseValue(ref reader, out var parsed)) return null;
            using var doc = parsed;
            var root = doc.RootElement;

            // An object around the array: {"verdicts": [...]}. The first array
            // property wins — a later one is a different field, not a better
            // guess at the same one.
            if (root.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in root.EnumerateObject())
                    if (prop.Value.ValueKind == JsonValueKind.Array)
                    {
                        root = prop.Value;
                        break;
                    }
            }

            return root.ValueKind == JsonValueKind.Array
                ? root.Deserialize<List<CandidateVerdict>>(Options)
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
