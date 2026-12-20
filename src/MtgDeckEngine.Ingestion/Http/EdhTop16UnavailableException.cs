namespace MtgDeckEngine.Ingestion.Http;

/// <summary>
/// EDHTop16 refused the request because of how its API is gated, not because
/// anything went wrong in transit.
///
/// Since late 2026 its production GraphQL endpoint answers every plain-text
/// query with "Only persisted queries are allowed in production", so the source
/// is simply not reachable without access its maintainers grant — their about
/// page points at their Discord. That is a standing condition, not a transient
/// failure, and the two deserve different handling: a retry fixes one and will
/// never fix the other.
///
/// The engine's tournament signal comes from TopDeck.gg, which sponsors
/// EDHTop16 and is therefore the same upstream data one hop earlier. At the time
/// this was written the graph held 56,182 tournament decks from TopDeck against
/// 125 left over from EDHTop16, so nothing material depends on this source.
/// </summary>
public sealed class EdhTop16UnavailableException(string detail)
    : InvalidOperationException(
        $"EDHTop16 is not available to this client: {detail} "
      + "Its GraphQL endpoint accepts only persisted queries, so plain-text "
      + "queries are refused regardless of retries. Set Ingestion:EnableEdhTop16 "
      + "to false, or ask the maintainers for access (edhtop16.com/about). "
      + "Tournament data otherwise comes from TopDeck.gg, which is the same "
      + "upstream source.")
{
    /// <summary>
    /// Whether a GraphQL error message is the persisted-query refusal rather
    /// than an ordinary query error.
    /// </summary>
    public static bool IsPersistedQueryRefusal(string? message)
        => message is not null
        && message.Contains("persisted quer", StringComparison.OrdinalIgnoreCase);
}
