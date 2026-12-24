using MtgDeckEngine.Core;
using MtgDeckEngine.Core.Brackets;
using MtgDeckEngine.Core.Interfaces;
using MtgDeckEngine.Core.Models;
using VDS.RDF;
using static MtgDeckEngine.Graph.DeckPacking;
using static MtgDeckEngine.Graph.DeckRecommendationQueries;
using static MtgDeckEngine.Graph.DeckScoring;

namespace MtgDeckEngine.Graph;

/// <summary>
/// Building a deck, as opposed to answering questions about one.
///
/// The same type as <c>DeckRecommendationService.cs</c>, split across two files
/// rather than two classes: <c>IDeckRecommendationService</c> declares both
/// halves, and the building half legitimately reuses the querying half's pool
/// fetch and derived strategy. A separate class would need three delegates
/// passed into it to say the same thing.
///
/// What came out as real collaborators instead is the part that had its own
/// reason to exist — <see cref="BasicLandSource"/> (its own query),
/// <see cref="BracketCapEnforcer"/> (its own service call),
/// <see cref="DeckPacking"/>, <see cref="DeckScoring"/> and
/// <see cref="DeckRecommendationQueries"/> (no dependencies at all). This file
/// is what is left: the orchestration, which cannot be pulled apart without
/// inventing seams the code does not have.
/// </summary>
public sealed partial class DeckRecommendationService
{
    public async Task<BudgetDeck> BuildBudgetDeckAsync(
        string commanderSlug,
        decimal totalBudgetEur,
        RecommendationFilter filter,
        CancellationToken ct)
        => await BuildBudgetDeckAsync(commanderSlug, totalBudgetEur, filter, null, ct)
            .ConfigureAwait(false);

    public Task<BudgetDeck> BuildBudgetDeckAsync(
        string commanderSlug,
        decimal totalBudgetEur,
        RecommendationFilter filter,
        int? maxBracket,
        CancellationToken ct)
        => BuildBudgetDeckAsync(commanderSlug, totalBudgetEur, filter, maxBracket, null, null, null, ct);

    public Task<BudgetDeck> BuildBudgetDeckAsync(
        string commanderSlug,
        decimal totalBudgetEur,
        RecommendationFilter filter,
        int? maxBracket,
        IReadOnlyList<string>? themeKeys,
        CancellationToken ct)
        => BuildBudgetDeckAsync(commanderSlug, totalBudgetEur, filter, maxBracket, null, null,
            DeckTheme.Resolve(themeKeys), ct);

    private async Task<BudgetDeck> BuildBudgetDeckAsync(
        string commanderSlug,
        decimal totalBudgetEur,
        RecommendationFilter filter,
        int? maxBracket,
        DeckStrategy? strategy,
        IReadOnlyList<CardRecommendation>? sharedPool,
        IReadOnlyList<DeckTheme>? themes,
        CancellationToken ct)
    {
        var constraint = maxBracket is int bracketTarget
            ? BracketConstraint.For(bracketTarget)
            : null;
        // Fetch a wide pool WITHOUT the EDHREC-inclusion requirement so
        // tournament-only staples and unpriced cards still surface.
        var poolFilter = filter with
        {
            Limit = 500,
            RequireInclusion = false,
            ExcludeBasicLands = false,
        };
        // Options mode fetches the pool once and passes it to every build:
        // the query is identical across brackets and strategies, and re-running
        // it a dozen times is the single most expensive thing this could do.
        var raw = sharedPool ?? await GetRecommendationsAsync(commanderSlug, poolFilter, ct);

        // De-dupe by oracle id and drop any land-less/nameless junk. Nonbasic
        // lands from the graph stay in the pool; basic lands are synthesised.
        var pool = raw
            .Where(c => !string.IsNullOrEmpty(c.OracleId) && !string.IsNullOrEmpty(c.Name))
            .GroupBy(c => c.OracleId, StringComparer.Ordinal)
            .Select(g => g.First())
            .Where(c => !IsBasicLand(c))
            // A card with no price in the graph cannot be budgeted. Treating it
            // as EUR 0 (the old `PriceEur ?? 0m` behaviour) let unpriced staples
            // like Force of Will and Tropical Island enter a "EUR 100" deck for
            // free, so the reported total bore no relation to what the deck costs.
            // Same semantic the recommendations budget filter already uses.
            .Where(c => c.PriceEur is not null)
            // Cards the target bracket forbids outright never enter the pool, so
            // neither the skeleton nor the upgrade pass can pick them up.
            .Where(c => constraint is null || !IsBannedByBracket(constraint, c))
            .ToList();

        var score = BuildScoreMap(pool, themes);
        var identity = DeckColorIdentity(pool);
        var quotas = ApplyThemeToQuotas(strategy?.Quotas ?? DeckBuildQuotas.Default, pool, themes);

        var lands    = pool.Where(IsLand).ToList();
        var nonlands = pool.Where(c => !IsLand(c)).ToList();

        // ---- Phase A — complete a legal deck as cheaply as possible ----
        // Manabase is all basics (€0); nonland slots take the cheapest cards per
        // role so the deck reaches ~99 for essentially no cost. Phase B then
        // spends the budget upgrading these fillers to the best cards that fit.
        var chosen = new List<CardRecommendation>(99);
        var inDeck = new HashSet<string>(StringComparer.Ordinal);
        var running = 0m;

        // Nonland skeleton: cheapest cards, honouring soft per-role targets, then
        // a second sweep to guarantee the 62-card nonland count.
        var nonlandTarget = quotas.Sum - quotas.Lands; // 62
        var bucketCount = new Dictionary<DeckBucket, int>();
        foreach (var card in nonlands.OrderBy(c => c.PriceEur ?? 0m))
        {
            if (chosen.Count >= nonlandTarget) break;
            var bucket = NonlandBucket(card);
            var target = QuotaFor(quotas, bucket);
            if (bucketCount.GetValueOrDefault(bucket) >= target) continue;
            if (!TryTake(card, totalBudgetEur, chosen, inDeck, ref running)) continue;
            bucketCount[bucket] = bucketCount.GetValueOrDefault(bucket) + 1;
        }
        foreach (var card in nonlands.OrderBy(c => c.PriceEur ?? 0m))
        {
            if (chosen.Count >= nonlandTarget) break;
            TryTake(card, totalBudgetEur, chosen, inDeck, ref running);
        }

        // Manabase: fill the land quota entirely with basics (free) for now.
        var basics = await _basics.BuildAsync(identity, quotas.Lands, ct).ConfigureAwait(false);
        chosen.AddRange(basics);

        // ---- Phase A2 — claim the bracket's slots before the budget is spent ----
        // Order is the whole fix here. Run after the upgrade pass and there is
        // nothing left to spend: a Neriv build closes at EUR 298.10 of 300, so
        // even a EUR 3.79 Game Changer is refused. Run before it and the
        // bracket's cards get first claim, with the upgrade pass spending the
        // remainder — which is the order a person builds in.
        //
        // Only when a bracket was asked for: passing one is the statement of
        // intent, and a caller that passes none still gets what it always got.
        var bracketPicks = constraint is null
            ? null
            : BracketTargeting.AddGameChangers(
                  chosen, inDeck, nonlands, score, totalBudgetEur, constraint, ref running);

        // ---- Phase B — upgrade within budget ----
        // Repeatedly apply the single most cost-efficient improving swap (replace
        // an in-deck card with a higher-score pool card of the same slot type)
        // while staying within budget. Never drops below 99, never exceeds budget.
        UpgradeWithinBudget(
            chosen, inDeck, lands, nonlands, score, totalBudgetEur, constraint, ref running,
            protectedOracleIds: bracketPicks);

        // ---- Phase C — bring the deck under the bracket cap ----
        var bracket = await CapEnforcer.EnforceAsync(
            commanderSlug, chosen, inDeck, lands, nonlands, score,
            totalBudgetEur, constraint, quotas, maxBracket, ct).ConfigureAwait(false);

        var total = chosen.Sum(c => c.PriceEur ?? 0m);
        var commanderName = commanderNames is null
            ? null
            : await commanderNames.ResolveAsync(commanderSlug, ct).ConfigureAwait(false);
        var themed = themes is { Count: > 0 };
        var themeMatches = themed
            ? chosen.Count(c => themes!.Any(t => t.Matches(c.OracleText)))
            : (int?)null;
        var themeCandidates = themed
            ? pool.Count(c => themes!.Any(t => t.Matches(c.OracleText)))
            : (int?)null;

        return new BudgetDeck(
            commanderSlug, total, chosen.Count, chosen, bracket, commanderName,
            themes?.Select(t => t.Key).ToList(), themeMatches, themeCandidates);
    }

    /// <summary>
    /// The candidate pool for a commander, fetched once so a batch of builds can
    /// share it.
    /// </summary>
    private Task<IReadOnlyList<CardRecommendation>> FetchPoolAsync(
        string commanderSlug, RecommendationFilter filter, CancellationToken ct)
        => GetRecommendationsAsync(commanderSlug, filter with
        {
            Limit = 500,
            RequireInclusion = false,
            ExcludeBasicLands = false,
        }, ct);

    /// <summary>
    /// The role mix of this commander's winning tournament decks, as a quota
    /// profile — what people who actually won with it chose to play.
    ///
    /// Returns null when there is not enough evidence. Averaging two decks
    /// produces a profile that describes those two decks and nothing else, so
    /// below <see cref="MinWinningDecks"/> the caller should fall back to the
    /// generic heuristics rather than dress up noise as data.
    /// </summary>
    public async Task<DeckStrategy?> DeriveWinningStrategyAsync(
        string commanderSlug, CancellationToken ct)
    {
        var commanderUri = MtgVocab.CommanderUri(commanderSlug);
        var sparql = $@"
PREFIX mtg: <{MtgVocab.Namespace}>

SELECT ?deck ?card ?typeLine ?oracleText WHERE {{
  ?deck  mtg:hasCommander <{commanderUri}> ; mtg:containsCard ?card .
  ?card  mtg:hasTypeLine ?typeLine .
  OPTIONAL {{ ?card mtg:hasOracleText ?oracleText }}

  # Only decks that made their event's own cut — not a flat 16, which in a
  # 20-player tournament is most of the field.
  ?entry mtg:hasDeck ?deck ; mtg:hasPlacement ?placement .
  OPTIONAL {{ ?entry mtg:inTournament ?t . ?t mtg:hasTopCutSize ?cutSize }}
  FILTER (?placement <= COALESCE(?cutSize, 16))
}}";

        var rs = await repo.QueryAsync(sparql, ct).ConfigureAwait(false);

        var perDeck = new Dictionary<string, Dictionary<CardRole, int>>(StringComparer.Ordinal);
        foreach (var row in rs)
        {
            if (row["deck"] is not IUriNode deck) continue;
            var role = CardRoleClassifier.Classify(Str(row, "typeLine"), Str(row, "oracleText"));
            var counts = perDeck.TryGetValue(deck.Uri.AbsoluteUri, out var c)
                ? c
                : perDeck[deck.Uri.AbsoluteUri] = new Dictionary<CardRole, int>();
            counts[role] = counts.GetValueOrDefault(role) + 1;
        }

        if (perDeck.Count < MinWinningDecks) return null;

        double Mean(CardRole r) => perDeck.Values.Average(d => (double)d.GetValueOrDefault(r));

        var quotas = NormaliseToNinetyNine(
            lands:     Mean(CardRole.Land),
            ramp:      Mean(CardRole.Ramp),
            draw:      Mean(CardRole.Draw),
            removal:   Mean(CardRole.Removal),
            creatures: Mean(CardRole.Creature),
            other:     Mean(CardRole.Other));

        return new DeckStrategy(
            "winners",
            "Tournament winners",
            $"The average role mix of {perDeck.Count} decks that made their event's top cut "
          + "with this commander, rather than a generic template.",
            quotas);
    }

    /// <summary>
    /// Below this many top-cut decks a derived profile describes those decks
    /// rather than the archetype, so the caller falls back to the heuristics.
    /// </summary>
    public const int MinWinningDecks = 5;

    /// <summary>
    /// Round a set of observed means into integer quotas summing to exactly 99.
    /// Largest-remainder, so the rounding error lands on whichever bucket was
    /// closest to rounding up anyway rather than always on the last one.
    /// </summary>
    private static DeckBuildQuotas NormaliseToNinetyNine(
        double lands, double ramp, double draw, double removal, double creatures, double other)
    {
        double[] raw = [lands, ramp, draw, removal, creatures, other];
        var total = raw.Sum();
        if (total <= 0) return DeckBuildQuotas.Default;

        var scaled = raw.Select(v => v / total * 99).ToArray();
        var floors = scaled.Select(v => (int)Math.Floor(v)).ToArray();
        var shortfall = 99 - floors.Sum();

        foreach (var i in Enumerable.Range(0, scaled.Length)
                     .OrderByDescending(i => scaled[i] - floors[i])
                     .Take(Math.Max(0, shortfall)))
            floors[i]++;

        return new DeckBuildQuotas(
            Lands: floors[0], Ramp: floors[1], Draw: floors[2],
            Removal: floors[3], Creatures: floors[4], Other: floors[5]);
    }

    public async Task<IReadOnlyList<DeckOption>> BuildDeckOptionsAsync(
        string commanderSlug,
        decimal totalBudgetEur,
        RecommendationFilter filter,
        IReadOnlyList<int>? brackets,
        IReadOnlyList<string>? strategyKeys,
        IReadOnlyList<string>? themeKeys,
        CancellationToken ct)
    {
        var themes = DeckTheme.Resolve(themeKeys);
        var wantedBrackets = brackets is { Count: > 0 }
            ? brackets.Where(b => b is >= 1 and <= 5).Distinct().OrderBy(b => b).ToList()
            // 5 is deliberately absent: it is not derivable from a card list, so
            // asking to build "a Bracket 5 deck" is asking for a Bracket 4 one.
            : [2, 3, 4];

        // What people actually won with, ahead of the generic templates. Null
        // when too few top-cut decks exist to average honestly, in which case
        // the heuristics are all there is.
        var derived = await DeriveWinningStrategyAsync(commanderSlug, ct).ConfigureAwait(false);
        var available = derived is null
            ? DeckStrategy.All
            : new[] { derived }.Concat(DeckStrategy.All).ToList();

        var wantedStrategies = strategyKeys is { Count: > 0 }
            ? available
                .Where(s => strategyKeys.Contains(s.Key, StringComparer.OrdinalIgnoreCase))
                .ToList()
            : available;
        if (wantedStrategies.Count == 0) wantedStrategies = [derived ?? DeckStrategy.Balanced];

        var pool = await FetchPoolAsync(commanderSlug, filter, ct).ConfigureAwait(false);

        // Each cell is an independent build plus at least one bracket call, so
        // run them together rather than serially — a 3x4 grid would otherwise
        // take the better part of a minute.
        var jobs =
            from bracket in wantedBrackets
            from strategy in wantedStrategies
            select BuildOptionAsync(
                commanderSlug, totalBudgetEur, filter, bracket, strategy, pool, themes, ct);

        var options = await Task.WhenAll(jobs).ConfigureAwait(false);

        return options
            .Where(o => o is not null)
            .Select(o => o!)
            // A cap that never bound produces the same deck as a lower one —
            // requesting Bracket 4 when the budget only reaches 3 is the common
            // case. Keep the lowest bracket that yields a given list, since
            // that is the honest label for it.
            .GroupBy(o => (o.StrategyKey, Cards: string.Join('|', o.Cards.Select(c => c.OracleId).OrderBy(x => x, StringComparer.Ordinal))))
            .Select(g => g.OrderBy(o => o.RequestedBracket).First())
            // Within a bracket the score is comparable; across brackets it is
            // not, since a higher bracket may use cards a lower one cannot.
            // Ordered by bracket then score so the trade-off reads directly.
            .OrderBy(o => o.Bracket)
            .ThenByDescending(o => o.Score)
            .ToList();
    }

    private async Task<DeckOption?> BuildOptionAsync(
        string commanderSlug,
        decimal totalBudgetEur,
        RecommendationFilter filter,
        int bracket,
        DeckStrategy strategy,
        IReadOnlyList<CardRecommendation> pool,
        IReadOnlyList<DeckTheme>? themes,
        CancellationToken ct)
    {
        var deck = await BuildBudgetDeckAsync(
            commanderSlug, totalBudgetEur, filter, bracket, strategy, pool, themes, ct)
            .ConfigureAwait(false);

        if (deck.Cards.Count == 0) return null;

        // Scored over nonland cards only. The manabase is ~37 of the 99 and
        // scores near zero for every strategy, so including it drags all the
        // options toward the same number and hides the difference between them.
        var score = BuildScoreMap(deck.Cards);
        var scored = deck.Cards.Where(c => !IsLand(c)).ToList();
        var mean = scored.Count == 0
            ? 0
            : scored.Average(c => score.TryGetValue(c.OracleId, out var v) ? v : 0);

        return new DeckOption(
            Bracket:            deck.Bracket?.Level ?? bracket,
            BracketLabel:       deck.Bracket?.Label ?? "",
            RequestedBracket:   bracket,
            StrategyKey:        strategy.Key,
            StrategyName:       strategy.Name,
            StrategyDescription: strategy.Description,
            Quotas:             strategy.Quotas,
            TotalPriceEur:      deck.TotalPriceEur,
            CardCount:          deck.CardCount,
            Score:              (decimal)Math.Round(mean, 4),
            ThemeMatchCount:    deck.ThemeMatchCount,
            ThemeCandidateCount: deck.ThemeCandidateCount,
            CommanderName:      deck.CommanderName,
            Cards:              deck.Cards,
            BracketDetail:      deck.Bracket);
    }
}
