using Microsoft.AspNetCore.Mvc;
using MtgDeckEngine.Core.Interfaces;
using MtgDeckEngine.Core.Models;

namespace MtgDeckEngine.Api.Controllers;

/// <summary>
/// Asking a checkable question about candidate cards, and checking the answer.
///
/// Two calls rather than one because the answering happens somewhere else —
/// paste the prompt where a model can read it, paste the JSON back. Nothing
/// here talks to a model, which is what makes the pair free to run and makes
/// the transport swappable later without touching the schema or the check.
/// </summary>
[ApiController]
[Route("api/decks")]
public sealed class CandidateVerificationController(
    ICandidateVerificationService verification) : ControllerBase
{
    /// <summary>
    /// Build the question. Served as text/plain so it can be piped to the
    /// clipboard: `bin/verify ... | pbcopy`.
    /// </summary>
    [HttpPost("verify-candidates")]
    // Not [Produces("text/plain")]: that constrains content negotiation, and a
    // validation failure here returns a JSON object, which negotiation then
    // refuses — the caller got 406 with no body instead of 400 explaining the
    // mistake. The success path sets its own content type on the ContentResult,
    // so the attribute bought nothing but the bug.
    [ProducesResponseType(typeof(string), StatusCodes.Status200OK, "text/plain")]
    public async Task<IActionResult> Build(
        [FromBody] VerifyCandidatesRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.DeckList))
            return BadRequest(new { error = "deckList is required." });
        if (request.Candidates is null or { Count: 0 })
            return BadRequest(new { error = "candidates is required." });

        var prompt = await verification.BuildPromptAsync(request, ct);

        // Unresolved candidates are not in the prompt, so say so here rather
        // than let the caller discover it as a silently missing verdict.
        if (prompt.UnresolvedCandidates.Count > 0)
            Response.Headers["X-Unresolved-Candidates"] =
                string.Join(", ", prompt.UnresolvedCandidates);

        return Content(prompt.Prompt, "text/plain");
    }

    /// <summary>Check an answer against the cards it claims to quote.</summary>
    [HttpPost("verify-candidates/apply")]
    public async Task<ActionResult<VerificationResult>> Apply(
        [FromBody] ApplyVerdictsRequest request,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.VerdictsJson))
            return BadRequest(new { error = "verdictsJson is required." });

        return Ok(await verification.ApplyAsync(request, ct));
    }
}
