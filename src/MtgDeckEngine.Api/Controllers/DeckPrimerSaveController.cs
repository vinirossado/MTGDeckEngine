using Microsoft.AspNetCore.Mvc;
using MtgDeckEngine.Core.Interfaces;
using MtgDeckEngine.Core.Models;

namespace MtgDeckEngine.Api.Controllers;

/// <param name="Name">What to call it in the deck list.</param>
/// <param name="DeckList">The list as text, in any exporter's format.</param>
/// <param name="Primer">The written primer, as markdown.</param>
/// <param name="Id">
/// Overwrite this saved deck instead of creating a new one. The id is what a
/// phone bookmarks, so editing a deck must keep it.
/// </param>
public sealed record SavePrimerRequest(
    string Name,
    string DeckList,
    string? Primer = null,
    string? CommanderSlug = null,
    string? Id = null);

/// <summary>
/// Saving a deck together with its primer, and reading the playable view back.
///
/// The point is the phone: paste the list once at a desk, then open the deck by
/// its id at the table. Everything the view needs is derived server-side, so the
/// client holds nothing but an id.
/// </summary>
[ApiController]
[Route("api/decks")]
public sealed class DeckPrimerSaveController(
    IDeckPrimerService primers,
    ISavedDeckService decks) : ControllerBase
{
    [HttpPost("primer/save")]
    public async Task<ActionResult<SavedDeck>> Save(
        [FromBody] SavePrimerRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.DeckList))
            return BadRequest(new { error = "deckList is required." });
        if (string.IsNullOrWhiteSpace(request.Name))
            return BadRequest(new { error = "name is required." });

        // Resolve through the primer service rather than trusting the raw text:
        // it is the thing that knows how to read a decklist, and saving an
        // unresolved name would store a card the view can never render.
        var view = await primers
            .BuildAsync(new DeckPrimerRequest(request.DeckList, request.Primer, request.CommanderSlug), ct);

        var cards = view.Cards
            .Where(c => !c.IsCommander)
            .SelectMany(c => Enumerable.Repeat(c, c.Quantity))
            .Select(c => new CardRecommendation(
                OracleId:      c.OracleId ?? "",
                Name:          c.Name,
                Category:      null,
                InclusionPct:  null,
                SynergyScore:  null,
                PriceEur:      c.PriceEur,
                ImageUrl:      c.ImageUrl,
                TypeLine:      c.TypeLine,
                IsGameChanger: c.IsGameChanger,
                OracleText:    c.OracleText))
            .ToList();

        var saved = await decks.SaveAsync(
            name:           request.Name,
            commanderSlug:  view.CommanderSlug ?? "",
            cards:          cards,
            bracket:        view.Bracket,
            notes:          null,
            budgetEur:      null,
            commanderName:  view.CommanderName,
            primer:         request.Primer,
            id:             request.Id,
            cancellationToken: ct);

        return Ok(saved);
    }

    /// <summary>
    /// The playable view of a deck already saved. The deck list is rebuilt from
    /// its stored slots, so this stays correct if the primer or the engine's
    /// analysis changes without the list changing.
    /// </summary>
    [HttpGet("{id}/primer")]
    public async Task<ActionResult<DeckPrimerView>> Get(string id, CancellationToken ct = default)
    {
        var deck = await decks.GetAsync(id, ct);
        if (deck is null) return NotFound();

        var text = DeckTextExporter.ToText(
            deck.Cards.Select(c => c.Name), deck.CommanderName);

        return Ok(await primers.BuildAsync(
            new DeckPrimerRequest(text, deck.Primer, deck.CommanderSlug), ct));
    }
}
