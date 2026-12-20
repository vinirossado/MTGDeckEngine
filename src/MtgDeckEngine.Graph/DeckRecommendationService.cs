using System.Globalization;
using System.Text;
using MtgDeckEngine.Core;
using MtgDeckEngine.Core.Brackets;
using MtgDeckEngine.Core.Interfaces;
using MtgDeckEngine.Core.Models;
using VDS.RDF;

using static MtgDeckEngine.Graph.DeckPacking;
using static MtgDeckEngine.Graph.DeckRecommendationQueries;
using static MtgDeckEngine.Graph.DeckScoring;

namespace MtgDeckEngine.Graph;

// brackets is optional so unit tests can construct the service with just a
// repository; when omitted the offline name-list estimator is used.
public sealed partial class DeckRecommendationService(
    IGraphRepository repo,
    IBracketService? brackets = null,
    ICommanderNameResolver? commanderNames = null) : IDeckRecommendationService
{
    private readonly IBracketService _brackets = brackets ?? new LocalBracketService();
    private readonly BasicLandSource _basics = new(repo);
    private BracketCapEnforcer? _capEnforcer;
    private BracketCapEnforcer CapEnforcer => _capEnforcer ??= new(_brackets);

    public async Task<IReadOnlyList<CardRecommendation>> GetRecommendationsAsync(
        string commanderSlug,
        RecommendationFilter filter,
        CancellationToken ct)
    {
        var sparql = BuildQuery(commanderSlug, filter);
        var rs = await repo.QueryAsync(sparql, ct).ConfigureAwait(false);
        var list = new List<CardRecommendation>(rs.Count);
        foreach (var row in rs)
        {
            var topCut = Dec(row, "topCutCount");
            var wins   = Dec(row, "wins");
            var losses = Dec(row, "losses");
            list.Add(new CardRecommendation(
                OracleId:            Str(row, "oracleId") ?? "",
                Name:                Str(row, "name") ?? "",
                Category:            Str(row, "categoryLabel"),
                InclusionPct:        Dec(row, "inclusion"),
                SynergyScore:        Dec(row, "synergy"),
                PriceEur:            Dec(row, "priceEur"),
                TopCutAppearances:   topCut.HasValue ? (int)topCut.Value : null,
                TournamentWins:      wins.HasValue ? (int)wins.Value : null,
                TournamentLosses:    losses.HasValue ? (int)losses.Value : null,
                IsGameChanger:       Bool(row, "gameChanger"),
                OracleText:          Str(row, "oracleText"),
                ImageUrl:            Str(row, "imageUrl"),
                TypeLine:            Str(row, "typeLine"),
                ColorIdentity:       Str(row, "colorIdentity")));
        }
        return list;
    }

    public async Task<CommanderMeta> GetCommanderMetaAsync(
        string commanderSlug,
        CancellationToken ct)
    {
        var commanderUri = MtgVocab.CommanderUri(commanderSlug);
        var sparql = BuildCommanderMetaQuery(commanderUri);
        var rs = await repo.QueryAsync(sparql, ct).ConfigureAwait(false);
        if (rs.Count == 0)
        {
            return new CommanderMeta(commanderSlug, 0, 0, null, null, null, 0, 0, null);
        }
        var row = rs.First();
        DateOnly? latest = null;
        var latestStr = Str(row, "latestDate");
        if (latestStr is not null
            && DateOnly.TryParse(latestStr, CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsed))
            latest = parsed;
        var entries = Dec(row, "entries");
        var topCuts = Dec(row, "topCuts");
        var winRate = Dec(row, "winRate");

        // EDHTop16 aggregates only exist for commanders we ingested from there
        // by name. Since TopDeck ingestion started identifying commanders, the
        // graph holds tournament decks for hundreds more — every one of which
        // reported a flat zero here, which reads as "never played" rather than
        // "we have no aggregate". Derive the figures from the entries we do hold.
        var derived = entries is null
            ? await GetDerivedMetaAsync(commanderUri, ct).ConfigureAwait(false)
            : null;

        var source = entries is not null ? CommanderMetaSource.EdhTop16Aggregate
                   : derived is { DeckCount: > 0 } ? CommanderMetaSource.DerivedFromEntries
                   : CommanderMetaSource.None;

        return new CommanderMeta(
            CommanderSlug:        commanderSlug,
            TournamentEntryCount: (int)(entries ?? derived?.DeckCount ?? 0m),
            TopCutCount:          (int)(topCuts ?? derived?.TopCuts ?? 0m),
            WinRate:              winRate ?? derived?.WinRate,
            ConversionRate:       Dec(row, "conversion") ?? derived?.ConversionRate,
            // Deliberately not derived: meta share is this commander's slice of
            // the whole format, and our slice of the format is not the format.
            MetaShare:            Dec(row, "metaShare"),
            Top4DeckCount:        (int)(Dec(row, "top4") ?? 0m),
            Top16DeckCount:       (int)(Dec(row, "top16") ?? 0m),
            LatestTopCutDate:     latest,
            Source:               source);
    }

    public IReadOnlyList<SparqlExplanation> ExplainRecommendations(
        string commanderSlug, RecommendationFilter filter) =>
    [
        new("card-pool",
            """
            Cards for this commander, with the filters from your request applied.

            Prices, images, colours and categories each come back through a
            grouped subquery rather than an inline OPTIONAL: a card carries
            several of each, and joining them inline multiplies the rows so
            LIMIT would keep only a handful of distinct cards.
            """,
            BuildQuery(commanderSlug, filter)),
    ];

    public IReadOnlyList<SparqlExplanation> ExplainBuildDeck(
        string commanderSlug, RecommendationFilter filter)
    {
        // Mirrors what BuildBudgetDeckAsync actually issues: the pool is fetched
        // without the inclusion requirement so tournament-only staples surface.
        var poolFilter = filter with
        {
            Limit = 500,
            RequireInclusion = false,
            ExcludeBasicLands = false,
        };

        return
        [
            new("deck-pool",
                """
                The candidate pool the builder draws from.

                Wider than /recommendations: RequireInclusion is off, so a card
                that never appears on EDHREC still surfaces if it shows up in
                this commander's tournament decks. Ranking, budget packing and
                the bracket cap all happen in C# over these rows, not in SPARQL.
                """,
                BuildQuery(commanderSlug, poolFilter)),

            new("basic-lands",
                """
                Real oracle ids and art for the basic lands used to complete the
                manabase. They are looked up rather than invented so the cards
                render; the builder then prices them at zero regardless.
                """,
                BuildBasicsQuery(["Plains", "Island", "Swamp", "Mountain", "Forest", "Wastes"])),
        ];
    }

    public IReadOnlyList<SparqlExplanation> ExplainCommanderMeta(string commanderSlug) =>
    [
        new("commander-meta",
            """
            EDHTop16's commander-level aggregates, plus top-4 and top-16 deck
            counts derived from ingested tournament entries.
            """,
            BuildCommanderMetaQuery(MtgVocab.CommanderUri(commanderSlug))),

        new("commander-meta-derived",
            """
            Fallback used when no EDHTop16 aggregate exists for the commander —
            true for anything sourced only from TopDeck. Computes the same
            figures from the tournament entries in the graph, counting a top cut
            against the event's own cut size rather than a flat 16.
            """,
            BuildDerivedMetaQuery(MtgVocab.CommanderUri(commanderSlug))),
    ];


    /// <summary>Commander metrics computed from tournament entries in the graph.</summary>
    private static string BuildDerivedMetaQuery(string commanderUri) => $@"
PREFIX mtg: <{MtgVocab.Namespace}>

SELECT (COUNT(DISTINCT ?deck) AS ?deckCount)
       (SUM(?wins) AS ?w) (SUM(?losses) AS ?l) (SUM(?isTopCut) AS ?topCuts)
WHERE {{
  ?deck  mtg:hasCommander <{commanderUri}> .
  ?entry mtg:hasDeck ?deck ; mtg:hasPlacement ?placement .
  OPTIONAL {{ ?entry mtg:inTournament ?t . ?t mtg:hasTopCutSize ?cutSize }}
  OPTIONAL {{ ?entry mtg:hasWinsSwiss     ?ws }}
  OPTIONAL {{ ?entry mtg:hasWinsBracket   ?wb }}
  OPTIONAL {{ ?entry mtg:hasLossesSwiss   ?ls }}
  OPTIONAL {{ ?entry mtg:hasLossesBracket ?lb }}
  BIND (COALESCE(?ws, 0) + COALESCE(?wb, 0) AS ?wins)
  BIND (COALESCE(?ls, 0) + COALESCE(?lb, 0) AS ?losses)
  # Against the event's own cut, not a flat 16: in a 20-player tournament
  # placing 16th is not a conversion, and assuming otherwise reported a 92%
  # conversion rate for commanders that had simply attended small events.
  BIND (IF(?placement <= COALESCE(?cutSize, 16), 1, 0) AS ?isTopCut)
}}";

    private static string BuildCommanderMetaQuery(string commanderUri) => $@"
PREFIX mtg: <{MtgVocab.Namespace}>
PREFIX xsd: <http://www.w3.org/2001/XMLSchema#>

SELECT ?entries ?topCuts ?winRate ?conversion ?metaShare
       (COUNT(DISTINCT ?top4Deck) AS ?top4)
       (COUNT(DISTINCT ?top16Deck) AS ?top16)
       (MAX(?date) AS ?latestDate)
WHERE {{
  OPTIONAL {{ <{commanderUri}> mtg:hasTournamentEntryCount    ?entries }}
  OPTIONAL {{ <{commanderUri}> mtg:hasTournamentTopCutCount   ?topCuts }}
  OPTIONAL {{ <{commanderUri}> mtg:hasTournamentWinRate       ?winRate }}
  OPTIONAL {{ <{commanderUri}> mtg:hasTournamentConversionRate ?conversion }}
  OPTIONAL {{ <{commanderUri}> mtg:hasMetaShare               ?metaShare }}
  OPTIONAL {{
    ?entry4 mtg:hasPlacement ?p4 ; mtg:hasDeck ?top4Deck .
    ?top4Deck mtg:hasCommander <{commanderUri}> .
    FILTER (?p4 <= 4)
  }}
  OPTIONAL {{
    ?entry16 mtg:hasPlacement ?p16 ; mtg:hasDeck ?top16Deck ; mtg:inTournament ?t .
    ?top16Deck mtg:hasCommander <{commanderUri}> .
    ?t mtg:hasDate ?date .
    FILTER (?p16 <= 16)
  }}
}}
GROUP BY ?entries ?topCuts ?winRate ?conversion ?metaShare";

    private sealed record DerivedMeta(
        int DeckCount, int TopCuts, decimal? WinRate, decimal? ConversionRate);

    /// <summary>
    /// Commander metrics computed from the tournament entries in this graph,
    /// for commanders EDHTop16 never gave us aggregates for.
    /// </summary>
    private async Task<DerivedMeta?> GetDerivedMetaAsync(string commanderUri, CancellationToken ct)
    {
        var sparql = BuildDerivedMetaQuery(commanderUri);
        var rs = await repo.QueryAsync(sparql, ct).ConfigureAwait(false);
        if (rs.Count == 0) return null;

        var row = rs.First();
        var decks = (int)(Dec(row, "deckCount") ?? 0m);
        if (decks == 0) return null;

        var wins   = Dec(row, "w") ?? 0m;
        var losses = Dec(row, "l") ?? 0m;
        var games  = wins + losses;
        var cuts   = (int)(Dec(row, "topCuts") ?? 0m);

        return new DerivedMeta(
            DeckCount:      decks,
            TopCuts:        cuts,
            WinRate:        games > 0 ? wins / games : null,
            ConversionRate: (decimal)cuts / decks);
    }

}
