namespace MtgDeckEngine.Core.Models;

/// <summary>One line of a primer, with the deck cards it names.</summary>
/// <param name="Text">The line as written.</param>
/// <param name="Cards">Deck cards this line names, in order of appearance.</param>
/// <param name="IsListItem">
/// The line was a bullet. Combo lines are bullets in every primer seen so far,
/// and prose paragraphs are not, so this is what separates "a line that names
/// two cards" from "a line that happens to mention two cards".
/// </param>
public sealed record PrimerLine(
    string Text,
    IReadOnlyList<string> Cards,
    bool IsListItem);

/// <summary>A heading and the lines under it.</summary>
public sealed record PrimerSection(string Title, IReadOnlyList<PrimerLine> Lines);

/// <summary>
/// A written primer, split into sections and linked to a deck's cards.
///
/// The parse is deliberately shallow — headings and bullets, nothing else. A
/// primer is prose written for people, and the only structure worth extracting
/// is the structure its author already imposed: what the sections are, and which
/// lines are lists. Everything else the view needs comes from the card links.
/// </summary>
public sealed record PrimerDocument(IReadOnlyList<PrimerSection> Sections)
{
    /// <summary>Every deck card the primer names anywhere.</summary>
    public IReadOnlyList<string> MentionedCards =>
        Sections
            .SelectMany(s => s.Lines)
            .SelectMany(l => l.Cards)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>
    /// Lines that name two or more cards — the primer's own combos, as its
    /// author wrote them.
    ///
    /// This is the half a combo database cannot supply. Commander Spellbook
    /// knows which pairs go infinite; it does not know that this deck's plan is
    /// "Metalworker producing at least 3 + Voltaic Construct", a line that only
    /// makes sense with the pilot's knowledge of how much mana Metalworker makes
    /// in this list.
    /// </summary>
    public IReadOnlyList<PrimerLine> ComboLines =>
        Sections
            .SelectMany(s => s.Lines)
            .Where(l => l.IsListItem && l.Cards.Count >= 2)
            .ToList();

    public static PrimerDocument Parse(string? markdown, IReadOnlyCollection<string> deckCards)
    {
        if (string.IsNullOrWhiteSpace(markdown))
            return new PrimerDocument([]);

        var sections = new List<PrimerSection>();
        var title = "";
        var lines = new List<PrimerLine>();

        void Flush()
        {
            if (title.Length > 0 || lines.Count > 0)
                sections.Add(new PrimerSection(title, lines.ToList()));
            lines.Clear();
        }

        foreach (var raw in markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Trim().Length == 0) continue;

            if (line.TrimStart().StartsWith('#'))
            {
                Flush();
                title = line.TrimStart().TrimStart('#').Trim();
                continue;
            }

            var trimmed = line.TrimStart();
            var isListItem = trimmed.StartsWith("- ", StringComparison.Ordinal)
                          || trimmed.StartsWith("* ", StringComparison.Ordinal);
            var text = isListItem ? trimmed[2..].Trim() : trimmed;

            var cards = PrimerCardLinker.Link(text, deckCards)
                .Select(m => m.CardName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            lines.Add(new PrimerLine(text, cards, isListItem));
        }

        Flush();
        return new PrimerDocument(sections);
    }
}
