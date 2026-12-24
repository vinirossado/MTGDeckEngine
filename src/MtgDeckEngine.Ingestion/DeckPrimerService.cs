using System.Globalization;
using Microsoft.Extensions.Logging;
using MtgDeckEngine.Core;
using MtgDeckEngine.Core.Brackets;
using MtgDeckEngine.Core.Interfaces;
using MtgDeckEngine.Core.Models;
using MtgDeckEngine.Ingestion.Dto;
using MtgDeckEngine.Ingestion.Http;
using MtgDeckEngine.Ingestion.Mappers;

namespace MtgDeckEngine.Ingestion;

/// <summary>
/// Assembles the navigable view of a deck: its cards, its combos from both
/// sources, and the edges between them.
/// </summary>
public sealed class DeckPrimerService(
    ScryfallBulkCache cache,
    IBracketService brackets,
    CommanderSpellbookClient spellbook,
    ILogger<DeckPrimerService> logger) : IDeckPrimerService
{
    public async Task<DeckPrimerView> BuildAsync(
        DeckPrimerRequest request,
        CancellationToken cancellationToken = default)
    {
        await cache.EnsureLoadedAsync(cancellationToken).ConfigureAwait(false);

        var entries = DeckListParser.Parse(request.DeckList).ToList();
        var resolved = new List<(DeckListEntry Entry, Dto.ScryfallCard Card)>();
        var unresolved = new List<string>();

        foreach (var e in entries)
        {
            if (cache.TryGetByName(e.Name, out var c) && c.OracleId is not null)
                resolved.Add((e, c));
            else
                unresolved.Add(e.Name);
        }

        var commander = ResolveCommander(resolved, request.CommanderSlug);
        var deckNames = resolved.Select(r => r.Card.Name).ToList();

        var document = PrimerDocument.Parse(request.Primer, deckNames);
        var bracket = await EvaluateAsync(commander, resolved, cancellationToken).ConfigureAwait(false);
        var playable = PlayableIn(commander);

        // Asked with this deck's cards, not the commander's EDHREC pool. The
        // ingested pool describes the archetype most people build, which for a
        // commander with both a casual and a competitive shell is the wrong one
        // — it reports cards "missing" that this list already runs.
        var spellbookResults = commander is null
            ? null
            : await spellbook.FindMyCombosAsync(commander.Name, deckNames, cancellationToken)
                .ConfigureAwait(false);

        var combos = BuildCombos(document, bracket, deckNames, playable, spellbookResults);
        var nearMisses = BuildNearMisses(spellbookResults, deckNames);

        // Card -> combos, built once here so the client never redoes the name
        // matching. Keyed on the deck's canonical name, which is what every
        // combo's Pieces already hold.
        var byCard = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var combo in combos)
            foreach (var piece in combo.Pieces)
            {
                if (!byCard.TryGetValue(piece, out var ids)) byCard[piece] = ids = [];
                ids.Add(combo.Id);
            }

        var cards = resolved
            .Select(r => ToCard(r.Entry, r.Card, byCard))
            .OrderBy(c => c.IsCommander ? 0 : 1)
            .ThenBy(c => c.Role)
            .ThenBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var orphans = string.IsNullOrWhiteSpace(request.Primer)
            ? []
            : PrimerCardLinker.Unlinked(request.Primer!.Split('\n'), deckNames, playable);

        logger.LogInformation(
            "Deck primer: {Cards} cards, {Sections} sections, {Combos} combos ({Primer} authored)",
            cards.Count, document.Sections.Count, combos.Count,
            combos.Count(c => c.Source == ComboSource.Primer));

        return new DeckPrimerView(
            CommanderName:    commander?.Name,
            CommanderSlug:    commander is null ? null : MtgVocab.Slugify(commander.Name),
            CardCount:        entries.Sum(e => e.Quantity),
            TotalPriceEur:    decimal.Round(TotalPrice(resolved), 2),
            Cards:            cards,
            Sections:         document.Sections,
            Combos:           combos,
            NearMisses:       nearMisses,
            UnresolvedCards:  unresolved,
            PrimerOrphans:    orphans,
            Bracket:          bracket);
    }

    // ---- combos ----------------------------------------------------------

    /// <summary>
    /// The primer's authored lines and Spellbook's pairs, merged.
    ///
    /// A Spellbook pair whose pieces a primer line already covers is dropped:
    /// the author's wording of a line is more useful than the database's, and
    /// showing both as separate combos double-counts the deck's plan. The
    /// comparison is on the piece set, so "Basalt Monolith + Rings of
    /// Brighthearth" in either order is one combo.
    /// </summary>
    private static List<PrimerCombo> BuildCombos(
        PrimerDocument document,
        DeckBracket? bracket,
        IReadOnlyCollection<string> deckNames,
        IReadOnlyCollection<string> playable,
        SpellbookFindCombosResults? spellbookResults)
    {
        var combos = new List<PrimerCombo>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var section in document.Sections)
            foreach (var line in section.Lines.Where(l => l.IsListItem && l.Cards.Count >= 2))
            {
                var key = PieceKey(line.Cards);
                if (!seen.Add(key)) continue;

                // Per line, not per deck: the top-level orphan list says the
                // primer has gone stale somewhere, this says which line.
                var missing = PrimerCardLinker.Unlinked([line.Text], deckNames, playable);

                combos.Add(new PrimerCombo(
                    Id:            $"primer-{combos.Count + 1:00}",
                    Source:        ComboSource.Primer,
                    Pieces:        line.Cards,
                    Text:          line.Text,
                    Section:       section.Title,
                    MissingPieces: missing,
                    Steps:         [],
                    Prerequisites: null));
            }

        // Spellbook's assembled combos, with their steps. Preferred over the
        // bracket response's bare name lists, which carry no explanation; the
        // bracket path stays as the fallback for when Spellbook is unreachable.
        var assembled = spellbookResults?.Included
            .Select(v => (Pieces: v.CardNames.ToList(), v.Description, NotablePrerequisites: v.PrerequisitesOrNull))
            .ToList()
            ?? (bracket?.TwoCardCombos ?? [])
                .Select(p => (Pieces: p.ToList(), Description: (string?)null, NotablePrerequisites: (string?)null))
                .ToList();

        foreach (var (pieces, description, prerequisites) in assembled)
        {
            // Spellbook names the cards its own way; map them onto the deck's
            // spelling so the card-to-combo edges actually join.
            var mapped = pieces
                .SelectMany(p => PrimerCardLinker.Link(p, deckNames).Select(m => m.CardName))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (mapped.Count < 2) continue;

            var key = PieceKey(mapped);
            if (!seen.Add(key)) continue;
            combos.Add(new PrimerCombo(
                Id:            $"spellbook-{combos.Count + 1:00}",
                Source:        ComboSource.Spellbook,
                Pieces:        mapped,
                Text:          string.Join(" + ", mapped),
                Section:       null,
                MissingPieces: [],
                Steps:         SplitSteps(description),
                Prerequisites: Blank(prerequisites)));
        }

        return combos;
    }

    /// <summary>
    /// Combos the deck is exactly one card short of, grouped so the card that
    /// covers the most of them sorts first.
    ///
    /// Exactly one, not "at least one": a combo missing three cards is not a
    /// near miss, it is a different deck. Spellbook's almostIncluded makes no
    /// such promise, so the gap is counted here against this deck's own list.
    /// </summary>
    private static List<ComboNearMiss> BuildNearMisses(
        SpellbookFindCombosResults? results, IReadOnlyCollection<string> deckNames)
    {
        if (results is null) return [];

        var inDeck = deckNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var misses = new List<ComboNearMiss>();

        foreach (var v in results.AlmostIncluded)
        {
            var pieces = v.CardNames.ToList();
            var missing = pieces.Where(p => !inDeck.Contains(p)).ToList();
            if (missing.Count != 1) continue;

            misses.Add(new ComboNearMiss(
                Id:            v.Id ?? $"near-{misses.Count + 1}",
                Pieces:        pieces,
                MissingCards:  missing,
                Produces:      v.FeatureNames.Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                Steps:         SplitSteps(v.Description),
                Prerequisites: Blank(v.NotablePrerequisites)));
        }

        // Order by how many combos each missing card covers, so the first rows
        // are the cards worth buying rather than an arbitrary slice.
        var coverage = misses
            .GroupBy(m => m.MissingCards[0], StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        return misses
            .OrderByDescending(m => coverage[m.MissingCards[0]])
            .ThenBy(m => m.MissingCards[0], StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static IReadOnlyList<string> SplitSteps(string? description)
        => string.IsNullOrWhiteSpace(description)
            ? []
            : description
                .Replace("\r\n", "\n", StringComparison.Ordinal)
                .Split('\n')
                .Select(l => l.Trim())
                .Where(l => l.Length > 0)
                .ToList();

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static string PieceKey(IEnumerable<string> pieces)
        => string.Join("|", pieces
            .Select(p => p.ToLowerInvariant())
            .OrderBy(p => p, StringComparer.Ordinal));

    // ---- cards -----------------------------------------------------------

    private static PrimerCard ToCard(
        DeckListEntry entry, Dto.ScryfallCard card, IReadOnlyDictionary<string, List<string>> byCard)
    {
        var dto = ScryfallToRdfMapper.ToDto(card);
        return new PrimerCard(
            Name:                dto.Name,
            OracleId:            dto.OracleId,
            Quantity:            entry.Quantity,
            IsCommander:         entry.IsCommander,
            PriceEur:            dto.PriceEur,
            ManaValue:           dto.ManaValue,
            TypeLine:            dto.TypeLine,
            OracleText:          dto.OracleText,
            ImageUrl:            dto.ImageUrl,
            Role:                CardRoleClassifier.Classify(dto.TypeLine, dto.OracleText),
            IsGameChanger:       dto.IsGameChanger,
            GameChangerCategory: GameChangers.CategoryOf(dto.Name),
            IsReserved:          dto.IsReserved,
            ComboIds:            byCard.TryGetValue(dto.Name, out var ids) ? ids : []);
    }

    private static decimal TotalPrice(IEnumerable<(DeckListEntry Entry, Dto.ScryfallCard Card)> resolved)
    {
        var total = 0m;
        foreach (var (entry, card) in resolved)
            if (decimal.TryParse(card.Prices?.Eur, NumberStyles.Any, CultureInfo.InvariantCulture, out var p))
                total += p * entry.Quantity;
        return total;
    }

    private Dto.ScryfallCard? ResolveCommander(
        IReadOnlyList<(DeckListEntry Entry, Dto.ScryfallCard Card)> resolved, string? slug)
    {
        var declared = resolved.FirstOrDefault(r => r.Entry.IsCommander);
        if (declared.Card is not null) return declared.Card;
        return !string.IsNullOrWhiteSpace(slug) && cache.TryGetBySlug(slug, out var c) ? c : null;
    }

    private List<string> PlayableIn(Dto.ScryfallCard? commander)
    {
        var identity = (commander?.ColorIdentity ?? []).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return cache.AllCards
            .Where(c => c.IsPlayableCard && !c.IsCommanderBanned)
            .Where(c => commander is null || (c.ColorIdentity ?? []).All(identity.Contains))
            .Select(c => c.Name)
            .ToList();
    }

    private async Task<DeckBracket?> EvaluateAsync(
        Dto.ScryfallCard? commander,
        IReadOnlyList<(DeckListEntry Entry, Dto.ScryfallCard Card)> resolved,
        CancellationToken ct)
    {
        var names = resolved
            .Where(r => !r.Entry.IsCommander)
            .SelectMany(r => Enumerable.Repeat(r.Card.Name, r.Entry.Quantity))
            .ToList();
        if (names.Count == 0) return null;

        var slug = commander is null ? "" : MtgVocab.Slugify(commander.Name);
        return await brackets.EvaluateAsync(slug, names, ct).ConfigureAwait(false);
    }
}
