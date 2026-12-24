using MtgDeckEngine.Core.Brackets;
using MtgDeckEngine.Core.Interfaces;
using MtgDeckEngine.Core.Models;
using MtgDeckEngine.Ingestion.Dto;
using MtgDeckEngine.Ingestion.Http;

namespace MtgDeckEngine.Ingestion;

/// <summary>
/// Turns a decklist line into everything the planners need to know about it.
///
/// Shared by the upgrade planner and the fit checker because the two must agree
/// about what a card is: they classify role and function the same way, and a
/// card that resolves for one and not the other would make their answers about
/// the same list contradict each other.
/// </summary>
public sealed class DeckCardResolver(ScryfallBulkCache cache)
{
    public DeckCardFact Resolve(string name)
        => Resolve(new DeckListEntry(name, 1, IsCommander: false));

    public DeckCardFact Resolve(DeckListEntry entry)
    {
        if (!cache.TryGetByName(entry.Name, out var c) || c.OracleId is null)
            return new DeckCardFact(entry.Name, entry.Quantity, entry.IsCommander, Resolved: false);

        var dto = Mappers.ScryfallToRdfMapper.ToDto(c);
        return new DeckCardFact(
            Name:              dto.Name,
            Quantity:          entry.Quantity,
            IsCommander:       entry.IsCommander,
            Resolved:          true,
            PriceEur:          dto.PriceEur,
            TypeLine:          dto.TypeLine,
            OracleText:        dto.OracleText,
            ManaValue:         dto.ManaValue,
            FirstReleasedAt:   dto.FirstReleasedAt,
            Role:              CardRoleClassifier.Classify(dto.TypeLine, dto.OracleText),
            Functions:         CardFunctions.Classify(dto.TypeLine, dto.OracleText, dto.ManaValue),
            IsCommanderBanned: dto.IsCommanderBanned,
            IsGameChanger:     dto.IsGameChanger,
            GameChangerCategory: GameChangers.CategoryOf(dto.Name),
            IsReserved:        dto.IsReserved,
            ColorIdentity:     dto.ColorIdentity);
    }

    /// <summary>The raw Scryfall entry, for the few checks a fact does not carry.</summary>
    public bool TryGetCard(string name, out ScryfallCard card) => cache.TryGetByName(name, out card!);
}
