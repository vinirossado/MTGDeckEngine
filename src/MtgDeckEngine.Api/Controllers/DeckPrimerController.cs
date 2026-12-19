using Microsoft.AspNetCore.Mvc;
using MtgDeckEngine.Core.Interfaces;

namespace MtgDeckEngine.Api.Controllers;

/// <summary>
/// The navigable view of a deck: cards, combos, and which cards belong to which.
/// </summary>
[ApiController]
[Route("api/decks")]
public sealed class DeckPrimerController(IDeckPrimerService primers) : ControllerBase
{
    /// <summary>
    /// Build the view. The primer is optional — without one you still get the
    /// card list and every combo Commander Spellbook finds in it.
    /// </summary>
    [HttpPost("primer")]
    public async Task<ActionResult<DeckPrimerView>> Build(
        [FromBody] DeckPrimerRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.DeckList))
            return BadRequest(new { error = "deckList is required." });

        return Ok(await primers.BuildAsync(request, ct));
    }
}
