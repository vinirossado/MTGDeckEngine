using Microsoft.Extensions.Logging;
using MtgDeckEngine.Core;
using MtgDeckEngine.Core.Brackets;
using MtgDeckEngine.Core.Interfaces;
using MtgDeckEngine.Core.Models;
using MtgDeckEngine.Ingestion.Dto;
using MtgDeckEngine.Ingestion.Http;
using VDS.RDF;

namespace MtgDeckEngine.Ingestion;

/// <summary>
/// Plans changes to a decklist the pilot already owns.
///
/// Card facts come from <see cref="ScryfallBulkCache"/> rather than the
/// triplestore, deliberately. The graph holds only cards that appeared in some
/// ingested deck — around 13,000 of Scryfall's 39,000 — so a pasted list
/// routinely contains cards it has never seen, and a candidate pool drawn from
/// it silently excludes everything nobody has played yet. The graph is the right
/// home for the <i>signal</i> (who plays what, and how it finishes); it is not a
/// card index.
/// </summary>
public sealed class DeckUpgradeService(
    ScryfallBulkCache cache,
    IBracketService brackets,
    IGraphRepository graph,
    ILogger<DeckUpgradeService> logger) : IDeckUpgradeService
{
    public async Task<DeckUpgradePlan> PlanAsync(
        DeckUpgradeRequest request,
        CancellationToken cancellationToken = default)
    {
        await cache.EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);

        var entries = DeckListParser.Parse(request.DeckList).ToList();
        var facts = entries.Select(Resolve).ToList();

        var notes = new List<string>();
        var commander = ResolveCommander(facts, request.CommanderSlug, notes);
        var identity = CommanderIdentity(commander);

        var resolved = facts.Where(f => f.Resolved).ToList();
        var unresolved = facts.Where(f => !f.Resolved).ToList();
        if (unresolved.Count > 0)
            notes.Add(
                $"{unresolved.Count} line(s) did not resolve against Scryfall and are excluded from "
              + "every total below, so the real deck price is at least this high: "
              + string.Join(", ", unresolved.Select(u => u.Name)));

        var cardCount = facts.Sum(f => f.Quantity);
        var priced = resolved.Where(f => f.PriceEur is > 0m).ToList();
        var total = priced.Sum(f => f.PriceEur!.Value * f.Quantity);

        var banned = resolved.Where(f => f.IsCommanderBanned).ToList();
        var overBudget = request.MaxCardPriceEur is { } cap
            ? resolved.Where(f => !f.IsCommanderBanned && f.PriceEur >= cap).ToList()
            : [];

        var leaving = banned.Concat(overBudget).ToList();
        var deckProfile = UpgradeScorer.Profile(resolved.Select(f => f.Functions));
        var inDeck = facts.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var pool = BuildPool(request, identity, inDeck, cancellationToken);
        logger.LogInformation(
            "Deck upgrade: {Cards} cards, {Leaving} leaving, {Pool} candidates in pool",
            cardCount, leaving.Count, pool.Count);

        var swaps = leaving
            .Select(card => BuildSwap(card, pool, deckProfile, request, banned.Contains(card)))
            .OrderByDescending(s => s.Out.PriceEur ?? 0m)
            .ToList();

        var (protectedCards, orphans) = ReadPrimer(request, resolved, identity, notes);
        var general = request.GeneralUpgrades > 0
            ? await BuildGeneralUpgradesAsync(
                  identity, inDeck, request, notes, cancellationToken).ConfigureAwait(false)
            : [];

        var before = await EvaluateAsync(commander, facts, cancellationToken).ConfigureAwait(false);
        var after = await EvaluateAsync(commander, Apply(facts, swaps), cancellationToken)
            .ConfigureAwait(false);

        AddStandingNotes(notes, request, leaving, swaps);

        return new DeckUpgradePlan(
            CommanderName:    commander?.Name,
            CommanderSlug:    commander is null ? null : MtgVocab.Slugify(commander.Name),
            CardCount:        cardCount,
            TotalPriceEur:    decimal.Round(total, 2),
            PricedCardCount:  priced.Count,
            Unresolved:       unresolved,
            Banned:           banned,
            Swaps:            swaps,
            GeneralUpgrades:  general,
            ProtectedByPrimer: protectedCards.ToList(),
            PrimerOrphans:    orphans,
            BracketBefore:    before,
            BracketAfter:     after,
            SavedEur:         decimal.Round(swaps.Sum(s => s.Out.PriceEur ?? 0m), 2),
            Notes:            notes);
    }

    // ---- resolution ------------------------------------------------------

    private DeckCardFact Resolve(DeckListEntry entry)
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

    /// <summary>
    /// The commander, from the list's command-zone section when it has one and
    /// from the caller's slug otherwise. Most plain exports carry no section, so
    /// the slug is the common path, not the fallback.
    /// </summary>
    private ScryfallCard? ResolveCommander(
        IReadOnlyList<DeckCardFact> facts, string? slug, List<string> notes)
    {
        var declared = facts.FirstOrDefault(f => f.IsCommander && f.Resolved);
        if (declared is not null && cache.TryGetByName(declared.Name, out var fromList))
            return fromList;

        if (!string.IsNullOrWhiteSpace(slug) && cache.TryGetBySlug(slug, out var fromSlug))
            return fromSlug;

        notes.Add(
            "No commander identified: the list has no command-zone section and no slug was given. "
          + "Colour identity is therefore unconstrained and the candidate pool is wider than it "
          + "should be.");
        return null;
    }

    /// <summary>
    /// A commander's colour identity as a set. An empty set is a real answer —
    /// a colourless commander — and must not be confused with "unknown", which
    /// is why the caller passes null for the latter.
    /// </summary>
    private static IReadOnlySet<string>? CommanderIdentity(ScryfallCard? commander)
        => commander is null
            ? null
            : (commander.ColorIdentity ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);

    // ---- candidate pool --------------------------------------------------

    private List<DeckCardFact> BuildPool(
        DeckUpgradeRequest request,
        IReadOnlySet<string>? identity,
        IReadOnlySet<string> inDeck,
        CancellationToken ct)
    {
        var cap = request.MaxCardPriceEur;
        var pool = new List<DeckCardFact>();

        foreach (var c in cache.AllCards)
        {
            ct.ThrowIfCancellationRequested();
            if (c.OracleId is null) continue;
            if (inDeck.Contains(c.Name)) continue;
            if (c.IsCommanderBanned) continue;
            if (!c.IsPlayableCard) continue;

            var legal = c.Legalities is not null
                && c.Legalities.TryGetValue("commander", out var v)
                && string.Equals(v, "legal", StringComparison.OrdinalIgnoreCase);
            if (!legal) continue;

            // Colour identity must be a subset of the commander's.
            if (identity is not null
                && (c.ColorIdentity ?? []).Any(sym => !identity.Contains(sym)))
                continue;

            // Unpriced cards are excluded on purpose: a budget plan cannot cost
            // a card it has no price for, and treating unpriced as free is how a
            // staple ends up recommended as a bargain.
            var price = c.Prices?.Eur is { } eur
                && decimal.TryParse(eur, System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture, out var p) ? p : (decimal?)null;
            if (price is null or <= 0m) continue;
            if (cap is { } limit && price >= limit) continue;

            if (request.OnlySuggestPrintedAfter is { } since
                && (c.FirstReleasedAt is null || c.FirstReleasedAt < since))
                continue;

            if ((c.TypeLine ?? "").Contains("Basic Land", StringComparison.OrdinalIgnoreCase))
                continue;

            pool.Add(Resolve(new DeckListEntry(c.Name, 1, IsCommander: false)));
        }

        return pool;
    }

    // ---- swaps -----------------------------------------------------------

    private static CardSwap BuildSwap(
        DeckCardFact leaving,
        IReadOnlyList<DeckCardFact> pool,
        CardFunction deckProfile,
        DeckUpgradeRequest request,
        bool isBanned)
    {
        var cap = request.MaxCardPriceEur ?? leaving.PriceEur ?? 1m;
        var target = Scorable(leaving);

        var ranked = pool
            .Select(c =>
            {
                var (score, why) = UpgradeScorer.Score(Scorable(c), target, deckProfile, cap);
                return new SwapCandidate(
                    Name:                c.Name,
                    PriceEur:            c.PriceEur,
                    TypeLine:            c.TypeLine,
                    OracleText:          c.OracleText,
                    FirstReleasedAt:     c.FirstReleasedAt,
                    IsGameChanger:       c.IsGameChanger,
                    GameChangerCategory: c.GameChangerCategory,
                    ManaOutput:          CardFunctions.ManaOutput(c.OracleText),
                    Score:               score,
                    Rationale:           why);
            })
            .OrderByDescending(c => c.Score)
            .ThenBy(c => c.PriceEur ?? decimal.MaxValue)
            .Take(Math.Max(1, request.SuggestionsPerCut))
            .ToList();

        return new CardSwap(leaving, CutReason(leaving, request, isBanned), ranked);
    }

    private static ScorableCard Scorable(DeckCardFact f) => new(
        f.Name, f.Role, f.Functions, CardFunctions.ManaOutput(f.OracleText), f.ManaValue, f.PriceEur,
        f.ColorIdentity?.ToHashSet(StringComparer.OrdinalIgnoreCase));

    private static string CutReason(DeckCardFact f, DeckUpgradeRequest request, bool isBanned)
    {
        if (isBanned) return "Banned in Commander — not an optional cut.";

        var reason = request.MaxCardPriceEur is { } cap
            ? $"EUR {f.PriceEur:0.00}, at or above the EUR {cap:0.00} cap."
            : $"EUR {f.PriceEur:0.00}.";

        if (f.IsReserved)
            reason += " On the Reserved List, so no reprint will ever bring this price down.";
        if (f.GameChangerCategory == Core.Brackets.GameChangerCategory.PermanentFastMana)
            reason += " Permanent Fast Mana Game Changer — cutting it also lowers the bracket.";

        return reason;
    }

    // ---- the primer as a protection list ---------------------------------

    /// <summary>
    /// Which cards the primer names, and which names it keeps that the deck has
    /// lost. Returns empty sets when there is no primer, which leaves every card
    /// eligible for a general upgrade — correct, if blunter.
    /// </summary>
    private (IReadOnlySet<string> Protected, IReadOnlyList<string> Orphans) ReadPrimer(
        DeckUpgradeRequest request,
        IReadOnlyList<DeckCardFact> resolved,
        IReadOnlySet<string>? identity,
        List<string> notes)
    {
        if (string.IsNullOrWhiteSpace(request.Primer))
            return (new HashSet<string>(StringComparer.OrdinalIgnoreCase), []);

        var deckNames = resolved.Select(f => f.Name).ToList();
        var lines = request.Primer.Split('\n');

        var mentioned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines)
            foreach (var m in PrimerCardLinker.Link(line, deckNames))
                mentioned.Add(m.CardName);

        // Orphans are checked against a wider index than the deck — a name the
        // deck no longer has is only recognisable as a card by looking outside it
        // — but not against the whole catalogue. Narrowed to cards this deck
        // could actually play: real ones, Commander-legal, inside the commander's
        // colour identity. Without the identity filter the primer's own list of
        // threats to fear (Cyclonic Rift, Blood Moon, Dockside Extortionist) came
        // back as cards the deck was missing.
        var candidates = cache.AllCards
            .Where(c => c.IsPlayableCard && !c.IsCommanderBanned)
            .Where(c => identity is null
                     || (c.ColorIdentity ?? []).All(identity.Contains))
            .Select(c => c.Name)
            .ToList();

        var orphans = PrimerCardLinker.Unlinked(lines, deckNames, candidates);

        notes.Add(
            $"The primer names {mentioned.Count} of the deck's {deckNames.Count} cards. Those are "
          + "held back from general upgrades — a card the primer names is doing a job its author "
          + "chose it for.");

        if (orphans.Count > 0)
            notes.Add(
                $"The primer still names {orphans.Count} card(s) the deck no longer contains: "
              + string.Join(", ", orphans)
              + ". A primer gives no sign when it goes stale — the line reads exactly as it always did.");

        return (mentioned, orphans);
    }

    /// <summary>
    /// Cards the deck does not run that win games in this format, ranked by how
    /// many ingested tournament decks play them.
    ///
    /// The first attempt at this ranked the deck's own cards by how much their
    /// function labels overlapped the union of every label in the deck, and
    /// proposed replacing the worst. That is unsound, and not by a tuning
    /// margin: similarity to a union punishes specialisation, so the deck's most
    /// singular cards — its sweeper, its one big threat — scored zero and were
    /// offered up first, to be replaced by whatever vanilla card shared their
    /// emptiness. It recommended cutting Sol Ring.
    ///
    /// Tournament frequency is a real signal and the graph already holds it. Its
    /// limits are worth stating rather than hiding: it is popularity across
    /// every deck of the format, so it favours generically strong cards over
    /// ones that fit a specific archetype, and it says nothing about what the
    /// card would replace. That is why this returns candidates to judge and
    /// never names a card to cut.
    /// </summary>
    private async Task<List<CardSwap>> BuildGeneralUpgradesAsync(
        IReadOnlySet<string>? identity,
        IReadOnlySet<string> inDeck,
        DeckUpgradeRequest request,
        List<string> notes,
        CancellationToken ct)
    {
        var rows = await graph.QueryAsync(StaplesQuery(identity, request.MaxCardPriceEur), ct)
            .ConfigureAwait(false);

        var picks = new List<SwapCandidate>();
        foreach (var row in rows)
        {
            var name = (row["name"] as ILiteralNode)?.Value;
            if (name is null || inDeck.Contains(name)) continue;
            if (!cache.TryGetByName(name, out var sc) || !sc.IsPlayableCard) continue;

            var fact = Resolve(new DeckListEntry(name, 1, IsCommander: false));
            var decks = int.TryParse((row["decks"] as ILiteralNode)?.Value, out var d) ? d : 0;

            picks.Add(new SwapCandidate(
                Name:                fact.Name,
                PriceEur:            fact.PriceEur,
                TypeLine:            fact.TypeLine,
                OracleText:          fact.OracleText,
                FirstReleasedAt:     fact.FirstReleasedAt,
                IsGameChanger:       fact.IsGameChanger,
                GameChangerCategory: fact.GameChangerCategory,
                ManaOutput:          CardFunctions.ManaOutput(fact.OracleText),
                Score:               decks,
                Rationale:           [$"played in {decks:N0} ingested tournament decks of this format"]));

            if (picks.Count >= request.GeneralUpgrades) break;
        }

        if (picks.Count == 0) return [];

        notes.Add(
            "General upgrades are ranked by how many tournament decks play the card, which is "
          + "popularity across the whole format rather than fit with this deck's plan — and the "
          + "ranking says nothing about what any of them would replace. Treat them as a shortlist "
          + "to judge, not as swaps.");

        var gameChangers = picks.Count(p => p.IsGameChanger);
        if (gameChangers > 0)
            notes.Add(
                $"{gameChangers} of them are Game Changers, so adding one moves the deck's bracket. "
              + "Check the Permanent Fast Mana count in particular — Bracket 4 allows three.");

        // One synthetic swap carrying the whole shortlist: these are additions,
        // and naming a card to cut for them would be the engine deciding
        // something only the pilot can.
        return
        [
            new CardSwap(
                Out: new DeckCardFact("(an open slot)", 1, false, Resolved: false),
                Reason: "Not forced by price or a ban — cards this format wins with that the deck does not run.",
                In: picks)
        ];
    }

    /// <summary>
    /// Colour-identity-compatible cards ranked by distinct ingested decks.
    ///
    /// Both aggregates sit in their own subquery. A card node carries many price
    /// and category triples, so joining them in one pattern multiplies the rows
    /// and the deck count comes back as a multiple of the truth.
    /// </summary>
    private static string StaplesQuery(IReadOnlySet<string>? identity, decimal? maxPriceEur)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"PREFIX mtg: <{MtgVocab.Namespace}>");
        sb.AppendLine("SELECT ?name ?decks WHERE {");
        sb.AppendLine("  { SELECT ?card (COUNT(DISTINCT ?deck) AS ?decks) WHERE {");
        sb.AppendLine("      ?deck a mtg:Deck ; mtg:containsCard ?card .");
        sb.AppendLine("    } GROUP BY ?card }");
        sb.AppendLine("  ?card mtg:hasName ?name .");

        if (identity is { Count: 0 })
        {
            sb.AppendLine("  FILTER NOT EXISTS { ?card mtg:hasColorIdentity ?ci }");
        }
        else if (identity is not null)
        {
            var allowed = string.Join(" ",
                identity.Select(c => $"<{MtgVocab.ColorUri(c)}>"));
            sb.AppendLine("  FILTER NOT EXISTS {");
            sb.AppendLine("    ?card mtg:hasColorIdentity ?ci .");
            sb.AppendLine($"    FILTER(?ci NOT IN ({allowed.Replace(" ", ", ")}))");
            sb.AppendLine("  }");
        }

        if (maxPriceEur is { } cap)
        {
            sb.AppendLine("  { SELECT ?card (MIN(?p) AS ?eur) WHERE { ?card mtg:hasPriceEur ?p } GROUP BY ?card }");
            sb.AppendLine($"  FILTER(?eur <= {RdfLiterals.Decimal(cap)})");
        }

        sb.AppendLine("} ORDER BY DESC(?decks) LIMIT 200");
        return sb.ToString();
    }

    /// <summary>The list as it would stand with every top suggestion taken.</summary>
    private static List<DeckCardFact> Apply(
        IReadOnlyList<DeckCardFact> facts, IReadOnlyList<CardSwap> swaps)
    {
        var out_ = swaps.Select(s => s.Out.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = facts.Where(f => !out_.Contains(f.Name)).ToList();
        result.AddRange(swaps
            .Where(s => s.In.Count > 0)
            .Select(s => new DeckCardFact(s.In[0].Name, 1, false, Resolved: true)));
        return result;
    }

    private async Task<DeckBracket?> EvaluateAsync(
        ScryfallCard? commander, IReadOnlyList<DeckCardFact> facts, CancellationToken ct)
    {
        var names = facts
            .Where(f => !f.IsCommander)
            .SelectMany(f => Enumerable.Repeat(f.Name, f.Quantity))
            .ToList();
        if (names.Count == 0) return null;

        var slug = commander is null ? "" : MtgVocab.Slugify(commander.Name);
        return await brackets.EvaluateAsync(slug, names, ct).ConfigureAwait(false);
    }

    private static void AddStandingNotes(
        List<string> notes,
        DeckUpgradeRequest request,
        IReadOnlyList<DeckCardFact> leaving,
        IReadOnlyList<CardSwap> swaps)
    {
        if (leaving.Count == 0 && request.MaxCardPriceEur is { } cap)
            notes.Add($"Nothing in the list reaches EUR {cap:0.00}; there is nothing to cut on price.");

        var fastMana = leaving.Count(f =>
            f.GameChangerCategory == Core.Brackets.GameChangerCategory.PermanentFastMana);
        if (fastMana > 0)
            notes.Add(
                $"{fastMana} of the cuts are Permanent Fast Mana. That is the hardest category to "
              + "replace at a lower price, because what makes those cards expensive is exactly what "
              + "makes them good — expect the rebuilt deck to be measurably slower, not merely cheaper.");

        var reserved = leaving.Count(f => f.IsReserved);
        if (reserved > 0)
            notes.Add(
                $"{reserved} of the cuts are on the Reserved List and can never be reprinted, so "
              + "waiting is not a strategy for those slots.");

        if (swaps.Any(s => s.In.Count == 0))
            notes.Add("Some cuts had no candidate in the pool at all — widen the price cap or the date filter.");
    }
}
