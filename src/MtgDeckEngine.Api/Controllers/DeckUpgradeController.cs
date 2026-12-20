using Microsoft.AspNetCore.Mvc;
using MtgDeckEngine.Core.Interfaces;
using MtgDeckEngine.Core.Models;

namespace MtgDeckEngine.Api.Controllers;

/// <summary>
/// Improving a list that already exists, as opposed to building one from a
/// commander slug. The input is a decklist in any exporter's text format; the
/// output is a diff — what to cut, why, and what to put in the slot.
/// </summary>
[ApiController]
[Route("api/decks")]
public sealed class DeckUpgradeController(IDeckUpgradeService upgrades) : ControllerBase
{
    /// <summary>
    /// Audit a list and propose replacements.
    ///
    /// Everything but the list itself is optional. Without
    /// <c>maxCardPriceEur</c> nothing is cut on price and the response is a pure
    /// audit — resolution, total, bans, bracket.
    /// </summary>
    [HttpPost("upgrade")]
    public async Task<ActionResult<DeckUpgradePlan>> Upgrade(
        [FromBody] DeckUpgradeRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.DeckList))
            return BadRequest(new { error = "deckList is required." });

        return Ok(await upgrades.PlanAsync(request, ct));
    }

    /// <summary>
    /// The same plan rendered as a pasteable decklist: the list with every top
    /// suggestion already taken. Served as text/plain so it can be piped
    /// straight into a file and imported.
    /// </summary>
    [HttpPost("upgrade/export")]
    // Not [ProducesResponseType(typeof(string), StatusCodes.Status200OK, "text/plain")]: that constrains content negotiation, and a
    // validation failure here returns a JSON object, which negotiation then
    // refuses — the caller got 406 with no body instead of 400 explaining the
    // mistake. The success path sets its own content type on the ContentResult,
    // so the attribute bought nothing but the bug.
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK, "text/plain")]
    public async Task<IActionResult> UpgradeExport(
        [FromBody] DeckUpgradeRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.DeckList))
            return BadRequest(new { error = "deckList is required." });

        var plan = await upgrades.PlanAsync(request, ct);

        var cut = plan.Swaps
            .Select(s => s.Out.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var kept = DeckListParser.Parse(request.DeckList)
            .Where(e => !e.IsCommander && !cut.Contains(e.Name))
            .SelectMany(e => Enumerable.Repeat(e.Name, e.Quantity))
            .ToList();

        // Nonbasic lands and spells are singleton in Commander, and the
        // shortlists overlap because they are ranked out of one shared pool. A
        // pick must therefore avoid both the other picks and whatever the deck
        // already kept, or the export is an illegal list.
        var added = SwapSelection
            .PickDistinct(plan.Swaps, kept)
            .Select(p => p.Replacement)
            .OfType<string>();

        var text = DeckTextExporter.ToText(kept.Concat(added), plan.CommanderName);
        return Content(text, "text/plain");
    }
}
