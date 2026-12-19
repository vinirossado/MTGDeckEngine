using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using MtgDeckEngine.Core.Brackets;
using MtgDeckEngine.Core.Models;
using MtgDeckEngine.Ingestion.Dto;

namespace MtgDeckEngine.Ingestion.Http;

/// <summary>
/// Client for Commander Spellbook's public backend
/// (<c>https://backend.commanderspellbook.com</c>). MIT-licensed, no auth on
/// read endpoints, OpenAPI schema published at <c>/schema/</c>.
///
/// We use it for the one thing our in-engine <see cref="Core.Brackets.BracketEvaluator"/>
/// structurally cannot do: detect two-card infinite combos, which are a hard
/// Bracket-4 trigger. Spellbook maintains the combo database, so calling their
/// estimator is more accurate than reimplementing it against stale name lists.
/// </summary>
public sealed class CommanderSpellbookClient(
    IHttpClientFactory httpFactory,
    ILogger<CommanderSpellbookClient> logger)
{
    public const string HttpClientName = "CommanderSpellbook";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Estimate the Commander Bracket for a decklist. Returns null when the
    /// service is unreachable or answers with an unusable payload — callers
    /// should fall back to the local estimator rather than fail the request.
    /// </summary>
    public async Task<DeckBracket?> EstimateBracketAsync(
        string commanderName,
        IReadOnlyCollection<string> cardNames,
        CancellationToken cancellationToken = default)
    {
        var request = new SpellbookBracketRequest
        {
            Commanders = [new SpellbookCardRef { Card = commanderName, Quantity = 1 }],
            Main = cardNames
                // Basic lands carry no bracket signal and just inflate the body.
                .Where(n => !IsBasicLand(n))
                .GroupBy(n => n, StringComparer.OrdinalIgnoreCase)
                .Select(g => new SpellbookCardRef { Card = g.Key, Quantity = g.Count() })
                .ToList(),
        };

        SpellbookBracketResponse? body;
        try
        {
            // Resolved per call rather than captured in the constructor: this
            // client is consumed by a singleton, and holding one HttpClient for
            // the app lifetime would pin a single handler past its rotation.
            using var http = httpFactory.CreateClient(HttpClientName);
            using var resp = await http
                .PostAsJsonAsync("estimate-bracket", request, Json, cancellationToken)
                .ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "Commander Spellbook estimate-bracket returned {StatusCode}", resp.StatusCode);
                return null;
            }
            body = await resp.Content
                .ReadFromJsonAsync<SpellbookBracketResponse>(Json, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            // Never let an external outage break deck building — the caller
            // degrades to the local name-list estimate.
            logger.LogWarning(ex, "Commander Spellbook estimate-bracket call failed");
            return null;
        }

        if (body?.BracketTag is null) return null;
        return ToDeckBracket(body);
    }

    private static DeckBracket ToDeckBracket(SpellbookBracketResponse r)
    {
        // Spellbook's bracketTag is their own severity ladder, not WotC's
        // brackets. "Ruthless" fires on >3 Game Changers OR mass land denial OR
        // a fast combo — all of which WotC puts at Bracket 4, not 5. Taking
        // their tag as the bracket reported a 4-Game-Changer deck with no
        // combos as cEDH.
        //
        // So use them for what they uniquely know — which cards are Game
        // Changers, which pairs combo and how fast, what is banned — and apply
        // WotC's published rules here.

        var gameChangers = r.Cards
            .Where(c => c.GameChanger && c.Card?.Name is not null)
            .Select(c => c.Card!.Name!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var banned = r.Cards
            .Where(c => c.Banned && c.Card?.Name is not null)
            .Select(c => c.Card!.Name!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var mld = r.Cards.Any(c => c.MassLandDenial);
        var extraTurnCards = r.Cards
            .Where(c => c.ExtraTurn && c.Card?.Name is not null)
            .Select(c => c.Card!.Name!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var extraTurns = extraTurnCards.Count > 0;

        // Spellbook flags Game Changer membership but not WotC's category, and
        // the Permanent Fast Mana count is its own limit at brackets 3 and 4.
        var fastManaGameChangers = gameChangers
            .Where(GameChangers.IsPermanentFastMana)
            .ToList();

        var twoCardCombos = r.Combos
            .Where(c => c.DefinitelyTwoCard && c.Relevant)
            .ToList();

        var comboParticipants = twoCardCombos
            .Select(c => (IReadOnlyList<string>)(c.Combo?.Uses
                .Select(u => u.Card?.Name)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => n!)
                .ToList() ?? []))
            .Where(names => names.Count > 0)
            .ToList();

        var (level, label) = BracketRules.Evaluate(new BracketRules.Signals(
            GameChangerCount:         gameChangers.Count,
            HasMassLandDenial:        mld,
            HasExtraTurns:            extraTurns,
            TwoCardCombos:            twoCardCombos.Count,
            HasBannedCards:           banned.Count > 0,
            FastManaGameChangerCount: fastManaGameChangers.Count,
            ExtraTurnCount:           extraTurnCards.Count));

        var reasons = new List<string>();
        if (banned.Count > 0)
            reasons.Add($"Banned in Commander: {string.Join(", ", banned)}.");
        if (gameChangers.Count > 0)
        {
            reasons.Add(gameChangers.Count > BracketRules.Bracket4MaxGameChangers
                ? $"{gameChangers.Count} Game Changers — more than the {BracketRules.Bracket4MaxGameChangers} Bracket 4 allows, so Bracket 5: {string.Join(", ", gameChangers)}."
                : gameChangers.Count > BracketRules.Bracket3MaxGameChangers
                    ? $"{gameChangers.Count} Game Changers — more than the {BracketRules.Bracket3MaxGameChangers} Bracket 3 allows: {string.Join(", ", gameChangers)}."
                    : $"{gameChangers.Count} Game Changer(s), within the {BracketRules.Bracket3MaxGameChangers} allowed at Bracket 3: {string.Join(", ", gameChangers)}.");

            if (fastManaGameChangers.Count > 0)
                reasons.Add(
                    $"{fastManaGameChangers.Count} of them are Permanent Fast Mana — Bracket 3 allows none and "
                  + $"Bracket 4 allows {BracketRules.Bracket4MaxFastManaGameChangers}: "
                  + $"{string.Join(", ", fastManaGameChangers)}.");
        }
        if (twoCardCombos.Count > 0)
        {
            var samples = twoCardCombos
                .Take(3)
                .Select(c => string.Join(" + ", c.Combo?.Uses
                    .Select(u => u.Card?.Name)
                    .Where(n => n is not null) ?? []))
                .Where(s => s.Length > 0);
            // Combo speed no longer grades anything: since December 2026,
            // Bracket 3 permits no two-card combo at any speed. Speed is still
            // reported, because how fast a combo assembles is what the pilot
            // actually needs to know.
            reasons.Add(
                $"{twoCardCombos.Count} two-card infinite combo(s), which Bracket 3 does not allow "
              + $"at any speed: {string.Join("; ", samples)}.");
        }
        if (mld) reasons.Add("Contains mass land denial, forbidden through Bracket 4 — forces Bracket 5.");
        if (extraTurnCards.Count > BracketRules.MaxFlatExtraTurnEffects)
            reasons.Add($"{extraTurnCards.Count} extra-turn effects: {string.Join(", ", extraTurnCards)}.");
        else if (extraTurns)
            reasons.Add("Contains one extra-turn effect.");
        if (reasons.Count == 0)
            reasons.Add("No Game Changers, combos, mass land denial or extra turns found.");
        reasons.Add(BracketRules.FloorNote);

        return new DeckBracket(
            Level:             level,
            Label:             label,
            GameChangerCount:  gameChangers.Count,
            GameChangersFound: gameChangers,
            HasMassLandDenial: mld,
            HasExtraTurns:     extraTurns,
            Reasons:           reasons,
            // Combo-aware and sourced from the maintained database, so unlike
            // the local evaluator this is not a floor-only guess.
            IsEstimate:        false,
            TwoCardCombos:     comboParticipants);
    }

    /// <summary>
    /// Combos a card pool contains, and combos it is missing cards for.
    ///
    /// Distinct from <see cref="EstimateBracketAsync"/>, which only reports what
    /// the list already assembles. The gap is the useful half for a builder:
    /// knowing that one card would unlock twelve infinite-mana lines is a
    /// different fact from knowing the deck currently has two.
    ///
    /// Returns null on any failure. Combo data enriches an ingest; it must never
    /// be able to fail one.
    /// </summary>
    public async Task<SpellbookFindCombosResults?> FindMyCombosAsync(
        string commanderName,
        IReadOnlyCollection<string> cardNames,
        CancellationToken cancellationToken = default)
    {
        var request = new SpellbookBracketRequest
        {
            Commanders = [new SpellbookCardRef { Card = commanderName, Quantity = 1 }],
            Main = cardNames
                .Where(n => !IsBasicLand(n))
                .GroupBy(n => n, StringComparer.OrdinalIgnoreCase)
                .Select(g => new SpellbookCardRef { Card = g.Key, Quantity = 1 })
                .ToList(),
        };

        try
        {
            using var http = httpFactory.CreateClient(HttpClientName);
            using var resp = await http
                .PostAsJsonAsync("find-my-combos", request, Json, cancellationToken)
                .ConfigureAwait(false);

            if (!resp.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "Commander Spellbook find-my-combos returned {Status} for {Commander}",
                    (int)resp.StatusCode, commanderName);
                return null;
            }

            var body = await resp.Content
                .ReadFromJsonAsync<SpellbookFindCombosResponse>(Json, cancellationToken)
                .ConfigureAwait(false);

            if (body?.Results is null) return null;

            logger.LogInformation(
                "Commander Spellbook: {Included} combos in pool, {Almost} missing cards, for {Commander}",
                body.Results.Included.Count, body.Results.AlmostIncluded.Count, commanderName);
            return body.Results;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning(ex, "Commander Spellbook find-my-combos failed for {Commander}", commanderName);
            return null;
        }
    }

    private static bool IsBasicLand(string name) => name is
        "Plains" or "Island" or "Swamp" or "Mountain" or "Forest" or "Wastes";
}
