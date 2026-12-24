using MtgDeckEngine.Core.Models;
using MtgDeckEngine.Ingestion.Dto;
using MtgDeckEngine.Ingestion.Http;

namespace MtgDeckEngine.Ingestion;

/// <summary>
/// Asks Commander Spellbook what the cards you own bring within reach.
///
/// One call, with the deck and the owned cards together: a combo it reports as
/// assembled that uses one of your cards is, by construction, one the deck
/// could not assemble without it. A second call on the deck alone would buy
/// nothing and cost a round trip.
/// </summary>
internal static class DeckFitCombos
{
    internal static async Task<IReadOnlyList<ComboUnlock>> FindAsync(
        CommanderSpellbookClient spellbook,
        string? commanderName,
        IReadOnlyCollection<string> deckNames,
        IReadOnlyCollection<string> ownedNames,
        List<string> notes,
        CancellationToken ct)
    {
        if (commanderName is null || ownedNames.Count == 0) return [];

        var results = await spellbook
            .FindMyCombosAsync(commanderName, deckNames.Concat(ownedNames).ToList(), ct)
            .ConfigureAwait(false);

        if (results is null)
        {
            // Never fatal: the slot ranking is the answer, and this enriches it.
            notes.Add("Commander Spellbook did not answer, so no combo was checked. "
                    + "That is not a finding of none.");
            return [];
        }

        // The commander is excluded from the request's main deck — Spellbook
        // takes it separately — but it must be in the set attribution counts as
        // held, or every line running through it is reported as one card short
        // of a card that is never not available.
        var unlocks = ComboAttribution.Attribute(
            results.Included.Select(ToVariant),
            results.AlmostIncluded.Select(ToVariant),
            Canonical(ownedNames),
            Canonical(deckNames.Append(commanderName)));

        var completed = unlocks.Sum(u => u.Completes.Count);
        if (completed > 0)
            notes.Add(
                $"{completed} combo(s) assemble only because of a card you own. Coverage cannot "
              + "see this — it ranks one card against one slot, and a combo is a relationship "
              + "between several — so read the two orderings separately.");

        return unlocks;
    }

    private static ComboVariant ToVariant(SpellbookVariant v) => new(
        Pieces:        Canonical(v.CardNames),
        Produces:      v.FeatureNames.ToList(),
        Steps:         SplitSteps(v.Description),
        Prerequisites: v.PrerequisitesOrNull);

    /// <summary>
    /// A double-faced card by its front face, which is the half a decklist and
    /// Spellbook both name. Applied to every side of the comparison — pieces
    /// included, or the two sides are matched in different spellings.
    ///
    /// Nothing fuzzier: both sides come from Scryfall and agree on accents and
    /// punctuation already, and a looser match would credit a card for a combo
    /// it is not in.
    /// </summary>
    private static List<string> Canonical(IEnumerable<string> names)
        => names.Select(Canonical).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    private static string Canonical(string name)
    {
        var split = name.IndexOf(" // ", StringComparison.Ordinal);
        return (split > 0 ? name[..split] : name).Trim();
    }

    private static List<string> SplitSteps(string? description)
        => string.IsNullOrWhiteSpace(description)
            ? []
            : description.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                         .ToList();
}
