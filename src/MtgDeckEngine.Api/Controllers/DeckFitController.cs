using Microsoft.AspNetCore.Mvc;
using MtgDeckEngine.Core.Interfaces;

namespace MtgDeckEngine.Api.Controllers;

/// <summary>
/// "Here are cards I own — where do they go in this deck?"
///
/// The inverse of <see cref="DeckUpgradeController"/>, which starts from what
/// should leave. A pilot holding cards starts from the cards.
/// </summary>
[ApiController]
[Route("api/decks")]
public sealed class DeckFitController(IDeckFitService fits) : ControllerBase
{
    /// <summary>
    /// Place owned cards into a deck's slots, and say why the rest cannot go in.
    ///
    /// The list comes either from <c>deckList</c> or from <c>savedDeckId</c>,
    /// which also supplies the deck's primer and commander — so the usual call
    /// is a deck id and a handful of names.
    /// </summary>
    [HttpPost("fit")]
    public async Task<ActionResult<DeckFitPlan>> Fit(
        [FromBody] DeckFitRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.DeckList)
            && string.IsNullOrWhiteSpace(request.SavedDeckId))
            return BadRequest(new { error = "deckList or savedDeckId is required." });

        if (request.OwnedCards is null or { Count: 0 })
            return BadRequest(new { error = "ownedCards is required and must not be empty." });

        return Ok(await fits.FitAsync(request, ct));
    }
}
