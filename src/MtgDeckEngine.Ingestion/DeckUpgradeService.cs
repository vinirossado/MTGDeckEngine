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
    IDeckVerdictStore verdictStore,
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
        var (verdicts, discarded) = await ReadVerdictsAsync(request, notes, cancellationToken)
            .ConfigureAwait(false);
        logger.LogInformation(
            "Deck upgrade: {Cards} cards, {Leaving} leaving, {Pool} candidates in pool, "
          + "{Verdicts} verdicts applied, {Discarded} discarded",
            cardCount, leaving.Count, pool.Count, verdicts.IsEmpty ? 0 : 1, discarded.Count);

        var rejected = new List<RejectedCandidate>();
        var swaps = leaving
            .Select(card => BuildSwap(card, pool, deckProfile, request, banned.Contains(card),
                                      verdicts, rejected))
            .OrderByDescending(s => s.Out.PriceEur ?? 0m)
            .ToList();

        var emptied = swaps.Where(sw => sw.In.Count == 0).Select(sw => sw.Out.Name).ToList();
        if (emptied.Count > 0)
            notes.Add(
                $"The review rejected every candidate for {emptied.Count} cut(s) "
              + $"({string.Join(", ", emptied)}), so those slots have no suggestion. The export "
              + "leaves them empty rather than filling them with a card the review threw out — "
              + "the list it returns is short by that many cards.");

        var (protectedCards, orphans) = ReadPrimer(request, resolved, identity, notes);
        var general = request.GeneralUpgrades > 0
            ? await new GeneralUpgradeFinder(graph, cache, Resolve1)
                  .FindAsync(identity, inDeck, request, notes, verdicts, rejected, cancellationToken)
                  .ConfigureAwait(false)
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
            RejectedOnReview: Dedupe(rejected),
            DiscardedVerdicts: discarded,
            Notes:            notes);
    }

    // ---- resolution ------------------------------------------------------

    private DeckCardFact Resolve1(string name)
        => Resolve(new DeckListEntry(name, 1, IsCommander: false));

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
        bool isBanned,
        VerdictIndex verdicts,
        List<RejectedCandidate> rejected)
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
            .ToList();

        // Review before truncation, not after. Filtering the top four would let
        // a rejected card consume a slot and leave three suggestions.
        var (kept, cut) = verdicts.Partition(ranked, c => c.Name, c => c.Score);
        rejected.AddRange(cut);

        var shortlist = kept
            .Take(Math.Max(1, request.SuggestionsPerCut))
            .Select(verdicts.Annotate)
            .ToList();

        return new CardSwap(leaving, CutReason(leaving, request, isBanned), shortlist);
    }

    // ---- review -----------------------------------------------------------

    /// <summary>
    /// Re-check verdicts the caller sent and build an index from the survivors.
    ///
    /// The check is repeated here rather than trusted from the earlier
    /// <c>/verify-candidates/apply</c> call. A caller can post verdicts straight
    /// to this endpoint, and an evidence check that can be skipped by choosing a
    /// different route is not a check.
    ///
    /// Only names the card index can resolve are asked about, so
    /// <see cref="VerificationResult.NotAsked"/> here means "no card by that
    /// name" rather than "off topic", and <c>Unanswered</c> is empty by
    /// construction — every key came from a verdict.
    /// </summary>
    private async Task<(VerdictIndex Index, List<string> Discarded)> ReadVerdictsAsync(
        DeckUpgradeRequest request, List<string> notes, CancellationToken cancellationToken)
    {
        var inline = VerdictJson.Parse(request.VerdictsJson);
        if (inline.Count == 0 && !string.IsNullOrWhiteSpace(request.VerdictsJson))
            notes.Add(
                "Verdicts were sent but none could be read from the payload, so only stored ones "
              + "apply below. An unreadable answer changes nothing on purpose.");

        var stored = string.IsNullOrWhiteSpace(request.SavedDeckId)
            ? []
            : await verdictStore.LoadAsync(request.SavedDeckId, cancellationToken)
                  .ConfigureAwait(false);

        // Inline wins over stored for the same card: it is the newer reading,
        // and the caller sent it in this request precisely to override.
        var inlineCards = inline.Select(v => v.Card).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var parsed = inline
            .Concat(stored.Where(v => !inlineCards.Contains(v.Card)))
            .ToList();

        if (parsed.Count == 0) return (VerdictIndex.Empty, []);

        if (stored.Count > 0)
            notes.Add(
                $"{stored.Count} verdict(s) stored on saved deck {request.SavedDeckId} were loaded "
              + $"and {inline.Count} sent with this request. Stored verdicts are re-checked against "
              + "the card text on every load, not trusted from when they were written — an errata "
              + "can invalidate a quote that was accurate at the time.");

        var oracles = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in parsed)
            if (cache.TryGetByName(v.Card, out var c))
                oracles[c.Name] = c.OracleText;

        var result = VerdictValidator.Check(parsed, oracles);

        var discarded = result.Checks
            .Where(c => !c.Accepted)
            .Select(c => $"{c.Verdict.Card}: {string.Join("; ", c.Problems)}")
            .Concat(result.NotAsked.Select(
                n => $"{n}: no card by that name, so its quote could not be checked"))
            .ToList();

        notes.Add(
            $"{result.Accepted.Count} of {parsed.Count} verdict(s) passed the evidence check and "
          + "were applied to the shortlists; a verdict that failed changed nothing. A quote proves "
          + "the evidence is real, not that the conclusion drawn from it is right.");

        return (VerdictIndex.FromChecked(result), discarded);
    }

    /// <summary>
    /// One entry per rejected card. The same card is offered for several cuts
    /// out of one pool, so an unfiltered list repeats it once per slot.
    /// </summary>
    private static List<RejectedCandidate> Dedupe(List<RejectedCandidate> rejected)
        => rejected
            .GroupBy(r => r.Card, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .OrderBy(r => r.Card, StringComparer.OrdinalIgnoreCase)
            .ToList();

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
