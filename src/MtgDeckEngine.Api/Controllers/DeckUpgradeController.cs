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
    [Produces("text/plain")]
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
            .SelectMany(e => Enumerable.Repeat(e.Name, e.Quantity));

        var added = plan.Swaps
            .Where(s => s.In.Count > 0)
            .Select(s => s.In[0].Name);

        var text = DeckTextExporter.ToText(kept.Concat(added), plan.CommanderName);
        return Content(text, "text/plain");
    }
}
