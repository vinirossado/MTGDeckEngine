namespace MtgDeckEngine.Core.Models;

public sealed record CardDto(
    string OracleId,
    string Name,
    IReadOnlyList<string> Colors,
    IReadOnlyList<string> ColorIdentity,
    string TypeLine,
    string? OracleText,
    decimal? PriceEur,
    decimal? PriceUsd,
    bool CommanderLegal,
    string? ImageUrl = null,
    bool IsGameChanger = false,
    /// <summary>Mana value. Null when the source did not report one.</summary>
    decimal? ManaValue = null,
    /// <summary>
    /// Earliest printing of this card across every set, not of the printing the
    /// price came from. Answers "was this card available when that list was
    /// built"; the printing date cannot, because the cheapest printing of an old
    /// card is usually a recent reprint.
    /// </summary>
    DateOnly? FirstReleasedAt = null,
    /// <summary>Set code of the printing the price was taken from.</summary>
    string? SetCode = null,
    /// <summary>
    /// On the Reserved List — it will never be reprinted, so its price has no
    /// reprint relief and the only budget answer is a replacement.
    /// </summary>
    bool IsReserved = false,
    /// <summary>
    /// Banned in Commander. Deliberately separate from <see
    /// cref="CommanderLegal"/>: a card absent from the legality map is unknown,
    /// not banned, and treating the two alike reports every unrecognised card as
    /// a forced cut.
    /// </summary>
    bool IsCommanderBanned = false);
