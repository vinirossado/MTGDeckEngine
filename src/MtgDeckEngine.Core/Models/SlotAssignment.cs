namespace MtgDeckEngine.Core.Models;

/// <summary>One slot a card could take, and how well it covers that slot's job.</summary>
public sealed record SlotOption(
    string SlotCardName, double Score, IReadOnlyList<string> Rationale);

/// <summary>A card's ranked claim on the deck's slots, best first.</summary>
public sealed record SlotBid(string CardName, IReadOnlyList<SlotOption> Options);

/// <summary>What a card actually got. <c>Taken</c> is null when every slot it
/// wanted went to a stronger claim and it had no other.</summary>
public sealed record SlotAward(string CardName, SlotOption? Taken);

/// <summary>
/// Gives each card a slot no other card has taken.
///
/// The mirror of <see cref="SwapSelection"/>: there many slots compete for one
/// candidate, here many candidates compete for one slot. Both exist because the
/// rankings are built independently and overlap by construction — a deck has one
/// worst ramp slot, and every mana rock you own ranks it first.
/// </summary>
public static class SlotAssignment
{
    /// <summary>
    /// Strongest claim first: the card whose best slot scores highest picks
    /// before one that merely also wants it, and each takes its best slot still
    /// free. Ties break by name so the answer does not depend on input order.
    /// </summary>
    public static IReadOnlyList<SlotAward> Assign(IEnumerable<SlotBid> bids)
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        return bids
            .OrderByDescending(b => b.Options.Count == 0 ? double.MinValue : b.Options[0].Score)
            .ThenBy(b => b.CardName, StringComparer.OrdinalIgnoreCase)
            .Select(b => new SlotAward(
                b.CardName,
                b.Options.FirstOrDefault(o => taken.Add(o.SlotCardName))))
            .ToList();
    }
}
