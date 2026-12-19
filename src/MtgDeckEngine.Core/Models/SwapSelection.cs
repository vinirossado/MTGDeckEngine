using MtgDeckEngine.Core.Interfaces;

namespace MtgDeckEngine.Core.Models;

/// <summary>
/// Turns per-slot shortlists into one list that can actually be played.
///
/// The shortlists overlap on purpose — they are ranked against the card leaving
/// each slot, out of one shared pool, so the same card tops two of them whenever
/// two similar cards are being cut. That is correct as advice and illegal as a
/// deck: taking the first pick from every swap put Konstrari Annex in twice,
/// once for Gaea's Cradle and once for Taiga, and Commander allows one of any
/// nonbasic card.
/// </summary>
public static class SwapSelection
{
    /// <summary>
    /// One replacement per swap, never repeating a card, in the order the swaps
    /// are given. Order is the priority: callers pass swaps most-expensive-cut
    /// first, so the slot that lost the most gets first choice from the pool.
    ///
    /// A swap whose every candidate is already taken yields null rather than a
    /// duplicate. The list then comes back short, which is honest — the engine
    /// found nothing left to offer for that slot.
    /// </summary>
    public static IReadOnlyList<(CardSwap Swap, string? Replacement)> PickDistinct(
        IEnumerable<CardSwap> swaps, IEnumerable<string>? alreadyInDeck = null)
    {
        var taken = new HashSet<string>(alreadyInDeck ?? [], StringComparer.OrdinalIgnoreCase);
        var picks = new List<(CardSwap, string?)>();

        foreach (var swap in swaps)
        {
            var pick = swap.In.FirstOrDefault(c => taken.Add(c.Name));
            picks.Add((swap, pick?.Name));
        }

        return picks;
    }
}
