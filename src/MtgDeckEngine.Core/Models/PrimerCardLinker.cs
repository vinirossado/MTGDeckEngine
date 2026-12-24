using System.Globalization;
using System.Text;

namespace MtgDeckEngine.Core.Models;

/// <summary>A card name found inside a line of primer prose.</summary>
/// <param name="CardName">The deck's canonical name for it.</param>
/// <param name="Mention">The text as the primer actually wrote it.</param>
/// <param name="Start">Index of the mention in the line.</param>
/// <param name="Length">Length of the mention in the line.</param>
/// <param name="Exact">
/// False when the mention only matched after normalisation or typo tolerance.
/// Surfaced so the UI can show that a link was inferred rather than read.
/// </param>
public readonly record struct CardMention(
    string CardName, string Mention, int Start, int Length, bool Exact);

/// <summary>
/// Finds the deck's cards inside hand-written primer text.
///
/// This is what makes a primer interactive rather than a wall of prose: once a
/// line like "Basalt Monolith + Rings of Brighthearth" is known to mention two
/// specific cards, clicking either card can light up every line it appears in.
///
/// Exact matching does not survive contact with a real primer. A primer is
/// written by a person, at speed, from memory, and the one this was built
/// against writes "Grimm Monolith", "Ashnod's Alter", "Alter of Dimentia" and
/// "Staff of Completion" for four cards it plays — none of which match their
/// printed names. It also writes a card by a fragment of its name
/// ("Wurmcoil" for Wurmcoil Engine), names two cards with a slash
/// ("Manifold/Voltaic Key"), and refers to a pair of cards by what they have in
/// common ("Any Karn").
///
/// So the scan is: walk the line's token n-grams longest-first, and match each
/// against the deck's names allowing a small edit distance and token-prefix
/// hits. Longest-first is what keeps "Basalt Monolith" from being reported as
/// two separate one-token matches.
/// </summary>
public static class PrimerCardLinker
{
    /// <summary>
    /// Longest card name worth trying, in tokens. Beyond this the scan costs
    /// more than it finds — the longest real card names are around six words.
    /// </summary>
    private const int MaxTokens = 6;

    /// <summary>
    /// A mention shorter than this is never fuzzy-matched. At four characters
    /// an edit distance of one reaches most other short words, so "Sol" would
    /// match "Soul" and every line mentioning either would link to both.
    /// </summary>
    private const int MinFuzzyLength = 6;

    public static IReadOnlyList<CardMention> Link(string line, IReadOnlyCollection<string> deckCards)
    {
        if (string.IsNullOrWhiteSpace(line) || deckCards.Count == 0) return [];

        var index = BuildIndex(deckCards);
        var tokens = Tokenize(line);
        var found = new List<CardMention>();
        var consumed = new bool[tokens.Count];

        for (var size = MaxTokens; size >= 1; size--)
        {
            for (var i = 0; i + size <= tokens.Count; i++)
            {
                if (AnyConsumed(consumed, i, size)) continue;

                var span = tokens.GetRange(i, size);
                var phrase = string.Join(' ', span.Select(t => t.Normalized));
                if (phrase.Length == 0) continue;

                var match = Resolve(phrase, index);
                if (match.Count == 0) continue;

                var start = span[0].Start;
                var length = span[^1].Start + span[^1].Length - start;
                var mention = line.Substring(start, length);

                foreach (var (cardName, exact) in match)
                    found.Add(new CardMention(cardName, mention, start, length, exact));

                MarkConsumed(consumed, i, size);
            }
        }

        return found.OrderBy(m => m.Start).ThenBy(m => m.CardName, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Shortest card name, in tokens, that the orphan scan will consider.
    ///
    /// One token is not enough, and this is not a tuning choice. A primer is
    /// English prose, and ordinary English words are also card names: scanning
    /// single tokens against the whole catalogue reported Library, Copy,
    /// Sacrifice, Manifest, Artifacts and X as cards the deck was missing,
    /// drowning the two real orphans in a hundred and twenty false ones.
    /// </summary>
    private const int MinOrphanTokens = 2;

    /// <summary>
    /// Card names the primer mentions that the deck does not contain.
    ///
    /// A primer and the list it describes drift apart the moment the list
    /// changes, and the primer gives no sign of it: a combo line keeps naming a
    /// card that was cut, and reads exactly as it always did. Reporting these is
    /// the only way the view stays honest about a deck it no longer describes.
    ///
    /// <paramref name="knownCardNames"/> should be narrowed by the caller to
    /// cards the deck could legally play. A primer mentions opposing cards too —
    /// this one names Cyclonic Rift, Blood Moon and Dockside Extortionist in its
    /// list of things to fear — and those are not missing from the deck, they
    /// were never meant to be in it.
    /// </summary>
    public static IReadOnlyList<string> Unlinked(
        IEnumerable<string> primerLines,
        IReadOnlyCollection<string> deckCards,
        IReadOnlyCollection<string> knownCardNames)
    {
        var deckIndex = BuildIndex(deckCards);
        var knownIndex = BuildIndex(knownCardNames);
        var orphans = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var line in primerLines)
        {
            var tokens = Tokenize(line);
            var consumed = new bool[tokens.Count];

            for (var size = MaxTokens; size >= MinOrphanTokens; size--)
            {
                for (var i = 0; i + size <= tokens.Count; i++)
                {
                    if (AnyConsumed(consumed, i, size)) continue;

                    var span = tokens.GetRange(i, size);

                    // A card name in prose is capitalised. Requiring it is what
                    // separates "Grim Monolith" from "infinite mana combo", and
                    // it costs nothing: a primer that lowercases its card names
                    // has no links to lose.
                    if (!span.All(t => t.Capitalized)) continue;

                    var phrase = string.Join(' ', span.Select(t => t.Normalized));
                    if (phrase.Length == 0) continue;

                    // Already in the deck — not an orphan, and not worth
                    // re-testing against the wider index.
                    if (Resolve(phrase, deckIndex).Count > 0)
                    {
                        MarkConsumed(consumed, i, size);
                        continue;
                    }

                    var known = Resolve(phrase, knownIndex);
                    if (known.Count == 0) continue;

                    foreach (var (cardName, _) in known) orphans.Add(cardName);
                    MarkConsumed(consumed, i, size);
                }
            }
        }

        return orphans.ToList();
    }

    // ---- matching --------------------------------------------------------

    private readonly record struct Token(string Normalized, int Start, int Length, bool Capitalized);

    private static Dictionary<string, List<string>> BuildIndex(IReadOnlyCollection<string> cards)
    {
        var index = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var card in cards)
        {
            foreach (var key in Keys(card))
            {
                if (!index.TryGetValue(key, out var list))
                    index[key] = list = [];
                if (!list.Contains(card, StringComparer.OrdinalIgnoreCase)) list.Add(card);
            }
        }
        return index;
    }

    /// <summary>
    /// The phrases that should resolve to this card: its whole normalised name,
    /// its front face, and the part before a comma.
    ///
    /// The last one is what lets "Any Karn" reach both Karns — a primer refers
    /// to a group of cards by the name they share, and the comma is where a
    /// Magic card name stops being the name and starts being the title.
    /// </summary>
    private static IEnumerable<string> Keys(string card)
    {
        var full = Normalize(card);
        yield return full;

        var split = card.IndexOf(" // ", StringComparison.Ordinal);
        if (split > 0) yield return Normalize(card[..split]);

        var comma = card.IndexOf(',', StringComparison.Ordinal);
        if (comma > 0) yield return Normalize(card[..comma]);
    }

    private static List<(string CardName, bool Exact)> Resolve(
        string phrase, Dictionary<string, List<string>> index)
    {
        if (index.TryGetValue(phrase, out var exact))
            return exact.Select(c => (c, true)).ToList();

        var results = new List<(string, bool)>();

        foreach (var (key, cards) in index)
        {
            if (!IsFuzzyMatch(phrase, key)) continue;
            foreach (var c in cards)
                if (!results.Any(r => string.Equals(r.Item1, c, StringComparison.OrdinalIgnoreCase)))
                    results.Add((c, false));
        }

        // An inferred match that reaches several cards names none of them: the
        // phrase is a word the names happen to share, not a mention. The exact
        // path above is deliberately exempt, because a key the index holds
        // outright may name a group on purpose ("Any Karn").
        return results.Count > 1 ? [] : results;
    }

    private static bool IsFuzzyMatch(string phrase, string key)
    {
        if (phrase.Length < MinFuzzyLength) return false;

        // A fragment of the name, on a token boundary: "wurmcoil" for
        // "wurmcoil engine". Whole leading token only, so "wurm" does not
        // reach it. Fanning out across several cards is handled by the
        // caller, not here — "mana" is a leading token of both Mana Vault
        // and Mana Crypt, and this rule cannot tell them apart.
        if (key.Length > phrase.Length
            && key.StartsWith(phrase, StringComparison.Ordinal)
            && key[phrase.Length] == ' ')
            return true;

        // Typos. One edit per six characters, which admits "grimm monolith"
        // for "grim monolith" and "alter of dimentia" for "altar of dementia"
        // while keeping "grim monolith" away from "basalt monolith".
        var budget = Math.Max(1, Math.Min(2, key.Length / 6));
        return Math.Abs(phrase.Length - key.Length) <= budget
            && EditDistanceWithin(phrase, key, budget);
    }

    /// <summary>
    /// Levenshtein distance, abandoned as soon as it provably exceeds
    /// <paramref name="budget"/>. The bound is what keeps this affordable: the
    /// scan runs it against every key for every n-gram of every line.
    /// </summary>
    private static bool EditDistanceWithin(string a, string b, int budget)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) previous[j] = j;

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            var rowMin = current[0];

            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(
                    Math.Min(current[j - 1] + 1, previous[j] + 1),
                    previous[j - 1] + cost);
                rowMin = Math.Min(rowMin, current[j]);
            }

            if (rowMin > budget) return false;
            (previous, current) = (current, previous);
        }

        return previous[b.Length] <= budget;
    }

    // ---- text ------------------------------------------------------------

    private static List<Token> Tokenize(string line)
    {
        var tokens = new List<Token>();
        var i = 0;

        while (i < line.Length)
        {
            while (i < line.Length && !IsWordChar(line[i])) i++;
            if (i >= line.Length) break;

            var start = i;
            while (i < line.Length && IsWordChar(line[i])) i++;

            var raw = line[start..i];
            tokens.Add(new Token(Normalize(raw), start, i - start, char.IsUpper(raw[0])));
        }

        return tokens;
    }

    /// <summary>
    /// Apostrophes are word characters so "Ashnod's" stays one token; a primer
    /// that writes "Ashnods Altar" still matches, because normalisation drops
    /// the apostrophe either way.
    /// </summary>
    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '\'' or '’' or '-';

    private static string Normalize(string input)
    {
        var decomposed = input.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        var lastWasSpace = true;

        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            if (ch is '\'' or '’') continue;              // dropped, not separated
            if (char.IsLetterOrDigit(ch)) { sb.Append(ch); lastWasSpace = false; continue; }
            if (!lastWasSpace) { sb.Append(' '); lastWasSpace = true; }
        }

        return sb.ToString().Trim();
    }

    private static bool AnyConsumed(bool[] consumed, int start, int size)
    {
        for (var k = start; k < start + size; k++) if (consumed[k]) return true;
        return false;
    }

    private static void MarkConsumed(bool[] consumed, int start, int size)
    {
        for (var k = start; k < start + size; k++) consumed[k] = true;
    }
}
