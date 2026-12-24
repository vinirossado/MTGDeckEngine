using Microsoft.Extensions.Logging;
using MtgDeckEngine.Core;
using MtgDeckEngine.Core.Interfaces;
using MtgDeckEngine.Core.Models;
using MtgDeckEngine.Ingestion.Dto;
using MtgDeckEngine.Ingestion.Http;

namespace MtgDeckEngine.Ingestion;

/// <summary>
/// Answers the inverse of the upgrade question: not "what should leave this
/// deck", but "here are cards I already own — where do they go".
///
/// The upgrade planner is cut-driven, so a card you own reaches it only if
/// something in the list is already being cut for price or a ban. With nothing
/// over the cap it has no slots to offer and the answer is empty, which is the
/// wrong shape for a pilot holding a box of cards.
/// </summary>
public sealed class DeckFitService(
    ScryfallBulkCache cache,
    IBracketService brackets,
    ISavedDeckService savedDecks,
    CommanderSpellbookClient spellbook,
    ILogger<DeckFitService> logger) : IDeckFitService
{
    private readonly DeckCardResolver resolver = new(cache);

    public async Task<DeckFitPlan> FitAsync(
        DeckFitRequest request, CancellationToken cancellationToken = default)
    {
        await cache.EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);

        var notes = new List<string>();
        var (deckList, primer, slug) = await ReadSourceAsync(request, notes, cancellationToken)
            .ConfigureAwait(false);

        var facts = DeckListParser.Parse(deckList).Select(resolver.Resolve).ToList();
        var resolved = facts.Where(f => f.Resolved).ToList();
        var commander = ResolveCommander(facts, slug, notes);
        var identity = commander is null
            ? null
            : (commander.ColorIdentity ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var inDeck = facts.Select(f => f.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var deckProfile = UpgradeScorer.Profile(resolved.Select(f => f.Functions));
        var protectedByPrimer = ProtectedBy(primer, resolved, notes);

        var misfits = new List<MisfitCard>();
        var viable = Screen(request.OwnedCards, inDeck, identity, misfits);

        // Before the slots are chosen, not after: a combo piece must never be
        // offered as one. The planner cut Victimize to make room for Altar of
        // Dementia, and Victimize is a piece of two lines the Altar is what
        // brings within reach — the swap paid for a combo by removing one.
        var (unlocks, comboPieces) = await DeckFitCombos.FindAsync(
            spellbook, commander?.Name,
            resolved.Where(f => !f.IsCommander).Select(f => f.Name).ToList(),
            viable.Select(f => f.Name).ToList(),
            notes, cancellationToken).ConfigureAwait(false);

        var offLimits = comboPieces.Select(p => p.CardName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var slots = resolved
            .Where(f => !f.IsCommander)
            .Where(f => !DeckSlots.IsBasicLand(f))
            .Where(f => !protectedByPrimer.Contains(f.Name))
            .Where(f => !offLimits.Contains(f.Name))
            .ToList();

        var bids = viable.Select(owned => new SlotBid(owned.Name, Rank(owned, slots, deckProfile)));
        var awards = SlotAssignment.Assign(bids);
        var byName = viable.ToDictionary(f => f.Name, StringComparer.OrdinalIgnoreCase);
        var slotByName = slots.ToDictionary(f => f.Name, StringComparer.OrdinalIgnoreCase);

        var fits = new List<FittedCard>();
        foreach (var award in awards)
        {
            var owned = byName[award.CardName];
            if (award.Taken is null)
            {
                var kindred = slots.Count(s => DeckSlots.SameKind(owned, s));
                misfits.Add(new MisfitCard(award.CardName, FitVerdict.NoSlotLeft,
                    kindred == 0
                        ? (DeckSlots.IsLand(owned)
                            ? "The deck has no replaceable land: every land in it is a basic, named by the primer, or a combo piece."
                            : "The deck offered no non-land slot: all of them are the commander, named by the primer, or a combo piece.")
                        : "Every slot it covers went to another card you own, and it had no second choice."));
                continue;
            }

            fits.Add(new FittedCard(
                Card:      owned,
                Replaces:  slotByName[award.Taken.SlotCardName],
                Coverage:  award.Taken.Score,
                DeckFit:   CardFunctions.Similarity(owned.Functions, deckProfile),
                Rationale: award.Taken.Rationale));
        }

        fits = fits.OrderByDescending(f => f.Coverage).ToList();
        logger.LogInformation(
            "Deck fit: {Owned} cards offered, {Fits} placed, {Misfits} not, over {Slots} open slots",
            request.OwnedCards.Count, fits.Count, misfits.Count, slots.Count);

        var before = await EvaluateAsync(slug, facts, cancellationToken).ConfigureAwait(false);
        var after = await EvaluateAsync(slug, Apply(facts, fits), cancellationToken)
            .ConfigureAwait(false);

        AddNotes(notes, request, fits, unlocks, before, after);

        return new DeckFitPlan(
            CommanderName:     commander?.Name,
            CommanderSlug:     slug,
            Fits:              fits,
            Misfits:           misfits.OrderBy(m => m.Verdict).ThenBy(m => m.Name).ToList(),
            Unlocks:           unlocks,
            AddedPriceEur:     Round(fits.Sum(f => f.Card.PriceEur ?? 0m)),
            RemovedPriceEur:   Round(fits.Sum(f => f.Replaces.PriceEur ?? 0m)),
            BracketBefore:     before,
            BracketAfter:      after,
            ProtectedByPrimer: protectedByPrimer.OrderBy(n => n).ToList(),
            ProtectedAsComboPiece: comboPieces,
            Notes:             notes);
    }

    // ---- input -----------------------------------------------------------

    /// <summary>
    /// The list, its primer and its commander, from the request or from the
    /// saved deck it names. A saved deck carries all three, so the common case
    /// is a deck id and a handful of card names — a pilot should not have to
    /// paste a list the engine already stores.
    /// </summary>
    private async Task<(string DeckList, string? Primer, string? Slug)> ReadSourceAsync(
        DeckFitRequest request, List<string> notes, CancellationToken ct)
    {
        var slug = request.CommanderSlug;
        if (string.IsNullOrWhiteSpace(request.SavedDeckId))
            return (request.DeckList, request.Primer, slug);

        var saved = await savedDecks.GetAsync(request.SavedDeckId, ct).ConfigureAwait(false);
        if (saved is null)
        {
            notes.Add($"No saved deck with id {request.SavedDeckId}; used the pasted list instead.");
            return (request.DeckList, request.Primer, slug);
        }

        var list = string.IsNullOrWhiteSpace(request.DeckList)
            ? string.Join('\n', saved.Cards.Select(c => $"1 {c.Name}"))
            : request.DeckList;

        return (list, request.Primer ?? saved.Primer, slug ?? saved.CommanderSlug);
    }

    private ScryfallCard? ResolveCommander(
        IReadOnlyList<DeckCardFact> facts, string? slug, List<string> notes)
    {
        var declared = facts.FirstOrDefault(f => f.IsCommander && f.Resolved);
        if (declared is not null && cache.TryGetByName(declared.Name, out var fromList))
            return fromList;
        if (!string.IsNullOrWhiteSpace(slug) && cache.TryGetBySlug(slug, out var fromSlug))
            return fromSlug;

        notes.Add(
            "No commander identified, so colour identity was not checked. A card this deck "
          + "cannot legally play may be reported as fitting.");
        return null;
    }

    // ---- screening -------------------------------------------------------

    /// <summary>
    /// Separates cards that could go in the deck from cards that cannot, and
    /// says which it is for each. The refusals are the useful half: "this is
    /// outside your colour identity" is an answer no ranking can give, and it is
    /// what a pilot going through a box actually needs told.
    /// </summary>
    private List<DeckCardFact> Screen(
        IReadOnlyList<string> owned,
        IReadOnlySet<string> inDeck,
        IReadOnlySet<string>? identity,
        List<MisfitCard> misfits)
    {
        var viable = new List<DeckCardFact>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var name in owned)
        {
            if (string.IsNullOrWhiteSpace(name)) continue;

            var fact = resolver.Resolve(name);
            if (!fact.Resolved)
            {
                misfits.Add(new MisfitCard(name, FitVerdict.Unresolved,
                    "No card by that name. Check the spelling — a typo and a card nobody has heard of look the same from here."));
                continue;
            }

            // Deduplicated after resolution, not before, so two spellings of one
            // card do not both bid for the same slot.
            if (!seen.Add(fact.Name)) continue;

            if (inDeck.Contains(fact.Name))
            {
                misfits.Add(new MisfitCard(fact.Name, FitVerdict.AlreadyInDeck, "The deck already runs it."));
                continue;
            }

            if (fact.IsCommanderBanned)
            {
                misfits.Add(new MisfitCard(fact.Name, FitVerdict.Banned, "Banned in Commander."));
                continue;
            }

            if (resolver.TryGetCard(fact.Name, out var card) && !card.IsPlayableCard)
            {
                misfits.Add(new MisfitCard(fact.Name, FitVerdict.NotAPlayableCard,
                    "Not a real card — a sticker, attraction, art-series or similar product. Scryfall reports these as Commander-legal."));
                continue;
            }

            if (identity is not null
                && (fact.ColorIdentity ?? []).FirstOrDefault(s => !identity.Contains(s)) is { } offending)
            {
                misfits.Add(new MisfitCard(fact.Name, FitVerdict.OutOfColorIdentity,
                    $"Its colour identity includes {offending}, which the commander does not."));
                continue;
            }

            viable.Add(fact);
        }

        return viable;
    }

    // ---- ranking ---------------------------------------------------------

    /// <summary>
    /// Every slot this card could take, best first.
    ///
    /// The price cap is the slot's own price rather than a budget: you already
    /// own the card, so what it costs is not a constraint — the term only has to
    /// stay on the same scale as the upgrade planner's so the two agree about
    /// what a given number means.
    /// </summary>
    private static IReadOnlyList<SlotOption> Rank(
        DeckCardFact owned, IReadOnlyList<DeckCardFact> slots, CardFunction deckProfile)
    {
        var candidate = UpgradeScorer.Scorable(owned);

        return slots
            .Where(slot => DeckSlots.SameKind(owned, slot))
            .Select(slot =>
            {
                var cap = slot.PriceEur ?? owned.PriceEur ?? 1m;
                var (score, why) = UpgradeScorer.Score(
                    candidate, UpgradeScorer.Scorable(slot), deckProfile, cap);
                return new SlotOption(slot.Name, score, why);
            })
            .OrderByDescending(o => o.Score)
            .ThenBy(o => o.SlotCardName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    // ---- result ----------------------------------------------------------

    private static List<DeckCardFact> Apply(
        IReadOnlyList<DeckCardFact> facts, IReadOnlyList<FittedCard> fits)
    {
        var out_ = fits.Select(f => f.Replaces.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return facts
            .Where(f => !out_.Contains(f.Name))
            .Concat(fits.Select(f => f.Card))
            .ToList();
    }

    private async Task<DeckBracket?> EvaluateAsync(
        string? slug, IReadOnlyList<DeckCardFact> facts, CancellationToken ct)
    {
        var names = facts
            .Where(f => !f.IsCommander)
            .SelectMany(f => Enumerable.Repeat(f.Name, f.Quantity))
            .ToList();
        return names.Count == 0 ? null : await brackets.EvaluateAsync(slug ?? "", names, ct).ConfigureAwait(false);
    }

    private IReadOnlySet<string> ProtectedBy(
        string? primer, IReadOnlyList<DeckCardFact> resolved, List<string> notes)
    {
        var mentioned = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(primer)) return mentioned;

        var deckNames = resolved.Select(f => f.Name).ToList();
        foreach (var line in primer.Split('\n'))
            foreach (var m in PrimerCardLinker.Link(line, deckNames))
                mentioned.Add(m.CardName);

        if (mentioned.Count > 0)
            notes.Add(
                $"The primer names {mentioned.Count} of the deck's cards, and none of them was "
              + "offered as a slot — a card the primer names is doing a job its author chose it for.");

        return mentioned;
    }

    private static void AddNotes(
        List<string> notes, DeckFitRequest request,
        IReadOnlyList<FittedCard> fits, IReadOnlyList<ComboUnlock> unlocks,
        DeckBracket? before, DeckBracket? after)
    {
        notes.Add(
            "Coverage says where a card goes, not that it is better than what is there. The "
          + "scorer compares function, role, mana output, colours and curve — properties of the "
          + "card — and knows nothing about what your deck doubles up on or needs. Judge each swap.");

        // Any, not the last: the list is ordered by coverage, so the lowest deck
        // fit is not the final row and testing that row only fires by luck.
        if (fits.Any(f => f.DeckFit < LowDeckFit))
            notes.Add(
                "Some placements have low deck fit: the card covers one slot but shares little "
              + "with the rest of the list. Those are the ones to look at hardest.");

        // The disagreement the two orderings exist to expose. Altar of Dementia
        // ranked last of six on coverage and was the only card completing a
        // line the deck already held two pieces of; saying so is the whole
        // point of reporting both.
        var buried = unlocks
            .Where(u => u.Completes.Count > 0)
            .Select(u => (u.CardName, Rank: fits.ToList().FindIndex(f => f.Card.Name == u.CardName)))
            .Where(x => x.Rank >= fits.Count / 2)
            .Select(x => x.CardName)
            .ToList();
        if (buried.Count > 0)
            notes.Add(
                $"Low on coverage but completing a combo: {string.Join(", ", buried)}. Coverage "
              + "ranks a card against the one card leaving a slot, so a piece that finishes a "
              + "line the deck already half holds has no way to show there.");

        if (before is not null && after is not null && after.Level > before.Level)
            notes.Add(
                $"Taking every swap moves the deck from bracket {before.Level} to {after.Level}.");

        if (request.MaxBracket is { } max && after is not null && after.Level > max)
            notes.Add(
                $"That is above the bracket {max} you asked for. Drop the Game Changers among the "
              + "placements, or accept the higher bracket.");
    }

    /// <summary>Below this a placement covers its slot but is foreign to the deck.</summary>
    private const double LowDeckFit = 0.25;

    private static decimal Round(decimal v) => decimal.Round(v, 2);
}
