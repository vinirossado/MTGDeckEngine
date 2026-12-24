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

/// <param name="InAssembled">Combos it is part of that the list already assembles.</param>
/// <param name="InNearMiss">Combos it is part of that are one card from assembling.</param>
public sealed record ComboPiece(string CardName, int InAssembled, int InNearMiss);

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

    /// <summary>
    /// Cards in the deck that some combo runs through, and must therefore not
    /// be offered as a slot.
    ///
    /// Near misses count, not only assembled combos: a piece of a line one card
    /// away is a door, and cutting it closes the door quietly. "One away" is
    /// measured against deck and owned cards together, as in <see cref="Attribute"/>
    /// — a line three cards away is a different deck and protects nothing.
    /// </summary>
    public static IReadOnlyList<ComboPiece> DeckPieces(
        IEnumerable<ComboVariant> assembled,
        IEnumerable<ComboVariant> almost,
        IReadOnlyCollection<string> deckNames,
        IReadOnlyCollection<string> ownedNames)
    {
        var deck = new HashSet<string>(deckNames, StringComparer.OrdinalIgnoreCase);
        var have = new HashSet<string>(deck, StringComparer.OrdinalIgnoreCase);
        have.UnionWith(ownedNames);

        var inAssembled = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var inNear = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var v in assembled)
            foreach (var p in v.Pieces.Where(deck.Contains).Distinct(StringComparer.OrdinalIgnoreCase))
                inAssembled[p] = inAssembled.GetValueOrDefault(p) + 1;

        foreach (var v in almost)
        {
            if (v.Pieces.Count(p => !have.Contains(p)) != 1) continue;
            foreach (var p in v.Pieces.Where(deck.Contains).Distinct(StringComparer.OrdinalIgnoreCase))
                inNear[p] = inNear.GetValueOrDefault(p) + 1;
        }

        return inAssembled.Keys.Concat(inNear.Keys)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(n => new ComboPiece(n, inAssembled.GetValueOrDefault(n), inNear.GetValueOrDefault(n)))
            .OrderByDescending(p => p.InAssembled)
            .ThenByDescending(p => p.InNearMiss)
            .ThenBy(p => p.CardName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
