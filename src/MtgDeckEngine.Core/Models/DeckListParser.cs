using System.Globalization;

namespace MtgDeckEngine.Core.Models;

/// <summary>One line of a parsed decklist.</summary>
/// <param name="Name">Card name with any set/collector/foil suffix stripped.</param>
/// <param name="Quantity">Copies. 1 when the line carried no count.</param>
/// <param name="IsCommander">
/// The line sat in a command-zone section. Note that a list with no section
/// headers at all cannot say which card is the commander, and this will be false
/// for every line — the caller must not read that as "no commander".
/// </param>
public readonly record struct DeckListEntry(string Name, int Quantity, bool IsCommander);

/// <summary>
/// Reads the plain "N Card Name" decklist format that Moxfield, Archidekt,
/// MTGGoldfish, TopDeck.gg and MTGO all export. The inverse of
/// <see cref="DeckTextExporter"/>.
///
/// Four shapes have to survive the same parse, because the exporters disagree:
/// <list type="bullet">
/// <item>Markdown section fences, <c>~~Commanders~~</c> / <c>~~Mainboard~~</c>,
/// which is how TopDeck.gg marks the command zone.</item>
/// <item>Bare or colon-suffixed headers — <c>Commander</c>, <c>Deck</c>,
/// <c>SIDEBOARD:</c> — matched on the bare word so a card line like
/// "1 Commander's Sphere" is never mistaken for one. Card lines carry a
/// quantity prefix; headers do not.</item>
/// <item>Set and collector suffixes, <c>Sol Ring (CMR) 472</c>, with an
/// optional <c>*F*</c> foil marker.</item>
/// <item>TopDeck.gg's literal <c>\n</c> escapes: their payload arrives as one
/// string with embedded escapes rather than real newlines.</item>
/// </list>
///
/// Sections that are not part of the 99 — sideboard, maybeboard, "considering"
/// — end the parse rather than being read as cards. A maybeboard silently
/// folded into the deck is the failure that matters here: it inflates the card
/// count past 100 and prices cards the pilot never owned.
/// </summary>
public static class DeckListParser
{
    private static readonly string[] CommandZoneHeaders =
        ["Commander", "Commanders", "Command Zone"];

    private static readonly string[] MainDeckHeaders =
        ["Mainboard", "Deck", "Maindeck", "Main"];

    /// <summary>
    /// Headers after which nothing belongs to the deck. Matched as a prefix,
    /// because exporters append counts ("Sideboard (7)").
    /// </summary>
    private static readonly string[] TerminalHeaders =
        ["Sideboard", "Maybeboard", "Considering", "Acquireboard", "Tokens"];

    public static IEnumerable<DeckListEntry> Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) yield break;

        var normalised = text
            .Replace("\\r\\n", "\n", StringComparison.Ordinal)
            .Replace("\\n", "\n", StringComparison.Ordinal)
            .Replace("\\'", "'", StringComparison.Ordinal)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');

        var inCommandZone = false;

        foreach (var raw in normalised.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("//", StringComparison.Ordinal)) continue;
            if (line.StartsWith('#')) continue;

            if (IsTerminalHeader(line)) yield break;
            if (IsHeader(line, CommandZoneHeaders)) { inCommandZone = true; continue; }
            if (IsHeader(line, MainDeckHeaders)) { inCommandZone = false; continue; }
            if (line.StartsWith("~~", StringComparison.Ordinal)) continue;

            var entry = ParseLine(line, inCommandZone);
            if (entry is not null) yield return entry.Value;
        }
    }

    private static DeckListEntry? ParseLine(string line, bool inCommandZone)
    {
        // "1 ", "1x ", "12 " — read the count before stripping suffixes, so a
        // name containing a digit is not mangled.
        var quantity = 1;
        var firstSpace = line.IndexOf(' ', StringComparison.Ordinal);
        if (firstSpace > 0)
        {
            var qtyPart = line[..firstSpace].TrimEnd('x', 'X');
            if (int.TryParse(qtyPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out var qty))
            {
                // A leading number that is not positive is still a count, just a
                // count of nothing — "0 Sol Ring" is how some exporters write a
                // card they removed. Dropping the line is the only reading that
                // is not wrong; keeping it would invent a card named "0 Sol Ring".
                if (qty <= 0) return null;
                quantity = qty;
                line = line[(firstSpace + 1)..].Trim();
            }
        }

        // "Sol Ring (CMR) 472 *F*" → "Sol Ring". The set code is the first
        // parenthesis; everything from there on is printing metadata.
        var parenIdx = line.IndexOf('(', StringComparison.Ordinal);
        if (parenIdx > 0) line = line[..parenIdx].TrimEnd();

        line = line.Trim();
        return line.Length == 0 ? null : new DeckListEntry(line, quantity, inCommandZone);
    }

    /// <summary>
    /// True when the line is a bare section header, optionally fenced in "~~",
    /// optionally colon-suffixed, optionally followed by a parenthesised count.
    /// </summary>
    private static bool IsHeader(string line, string[] names)
    {
        var bare = StripHeaderDecoration(line);
        foreach (var n in names)
            if (bare.Equals(n, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static bool IsTerminalHeader(string line)
    {
        var bare = StripHeaderDecoration(line);
        foreach (var n in TerminalHeaders)
            if (bare.StartsWith(n, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static string StripHeaderDecoration(string line)
    {
        var bare = line.Trim('~', ' ', ':');
        var paren = bare.IndexOf('(', StringComparison.Ordinal);
        if (paren > 0) bare = bare[..paren].TrimEnd();
        return bare;
    }
}
