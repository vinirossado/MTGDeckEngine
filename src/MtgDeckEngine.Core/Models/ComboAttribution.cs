namespace MtgDeckEngine.Core.Models;

/// <summary>A combo as a source reported it, stripped to what attribution needs.</summary>
public sealed record ComboVariant(
    IReadOnlyList<string> Pieces,
    IReadOnlyList<string> Produces,
    IReadOnlyList<string> Steps,
    string? Prerequisites);

/// <param name="OwnedPieces">Which of your cards it needs — more than one when a pair arrives together.</param>
public sealed record UnlockedCombo(
    IReadOnlyList<string> Pieces,
    IReadOnlyList<string> OwnedPieces,
    IReadOnlyList<string> Produces,
    IReadOnlyList<string> Steps,
    string? Prerequisites);

/// <param name="OneCardAway">Combos that would assemble if one further card joined.</param>
public sealed record ComboUnlock(
    string CardName,
    IReadOnlyList<UnlockedCombo> Completes,
    int OneCardAway);

/// <summary>
/// Which combos a card you own brings within reach.
///
/// A slot score cannot answer this: it ranks a card against the one card
/// leaving a slot, and a combo is a relationship between several. Measured on a
/// real list the two disagree sharply — Altar of Dementia ranked last of six on
/// coverage and was the only one completing a line the deck already held two
/// pieces of.
/// </summary>
public static class ComboAttribution
{
    /// <summary>
    /// Combos assembled only because of a card you own, and how many each card
    /// leaves one short.
    ///
    /// A combo using none of your cards was already assembled and is not an
    /// unlock. "One short" is counted against deck-plus-owned rather than taken
    /// from the source: a report of "almost included" promises nothing about
    /// how many cards are missing, and a combo three cards away is a different
    /// deck, not a near miss.
    /// </summary>
    public static IReadOnlyList<ComboUnlock> Attribute(
        IEnumerable<ComboVariant> assembled,
        IEnumerable<ComboVariant> almost,
        IReadOnlyCollection<string> ownedNames,
        IReadOnlyCollection<string> deckNames)
    {
        var owned = new HashSet<string>(ownedNames, StringComparer.OrdinalIgnoreCase);
        var have = new HashSet<string>(deckNames, StringComparer.OrdinalIgnoreCase);
        have.UnionWith(owned);

        var completes = ownedNames.ToDictionary(
            n => n, _ => new List<UnlockedCombo>(), StringComparer.OrdinalIgnoreCase);
        var nearby = ownedNames.ToDictionary(n => n, _ => 0, StringComparer.OrdinalIgnoreCase);

        foreach (var v in assembled)
        {
            var mine = v.Pieces.Where(owned.Contains).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (mine.Count == 0) continue;

            var unlocked = new UnlockedCombo(v.Pieces, mine, v.Produces, v.Steps, v.Prerequisites);
            foreach (var m in mine) completes[m].Add(unlocked);
        }

        foreach (var v in almost)
        {
            if (v.Pieces.Count(p => !have.Contains(p)) != 1) continue;
            foreach (var m in v.Pieces.Where(owned.Contains).Distinct(StringComparer.OrdinalIgnoreCase))
                nearby[m]++;
        }

        return ownedNames
            .Select(n => new ComboUnlock(n, completes[n], nearby[n]))
            .Where(u => u.Completes.Count > 0 || u.OneCardAway > 0)
            .OrderByDescending(u => u.Completes.Count)
            .ThenByDescending(u => u.OneCardAway)
            .ThenBy(u => u.CardName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
