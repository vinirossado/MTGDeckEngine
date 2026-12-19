using MtgDeckEngine.Core.Models;

namespace MtgDeckEngine.Core.Interfaces;

public interface ISavedDeckService
{
    Task<SavedDeck> SaveAsync(
        string name,
        string commanderSlug,
        IReadOnlyList<CardRecommendation> cards,
        DeckBracket? bracket,
        string? notes,
        decimal? budgetEur,
        string? commanderName = null,
        string? primer = null,
        /// <summary>
        /// Overwrite this deck instead of creating a new one. A saved deck's id
        /// is what the phone bookmarks, so editing one has to keep it — minting
        /// a fresh id on every save silently breaks every link to it.
        /// </summary>
        string? id = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<SavedDeckSummary>> ListAsync(
        string? commanderSlug = null,
        CancellationToken cancellationToken = default);

    Task<SavedDeck?> GetAsync(string id, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(string id, CancellationToken cancellationToken = default);
}
