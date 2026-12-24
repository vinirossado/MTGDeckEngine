using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace MtgDeckEngine.IntegrationTests;

/// <summary>
/// Every branch in the API that rejects a request, and the boundary each one
/// sits on.
///
/// This is the half of a controller worth testing. The bodies delegate, but the
/// guards decide whether a caller gets a 400 explaining the mistake or a 500
/// from somewhere deep in the service — and a guard written with <c>&lt;</c>
/// where it meant <c>&lt;=</c> looks identical in review.
///
/// Boundaries get the pair rule 04 asks for: the last value that is refused and
/// the first that is accepted. "Accepted" here means "not rejected by the
/// guard" — these cases deliberately do not assert a 200, because with an empty
/// graph the work behind the guard has nothing to do.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ControllerValidationTests(ApiFactory api)
{
    private HttpClient Client => api.CreateClient();

    private static void AssertRejected(HttpResponseMessage res, string what)
        => Assert.True(res.StatusCode == HttpStatusCode.BadRequest,
            $"{what} should be rejected with 400, got {(int)res.StatusCode}");

    private static void AssertPastTheGuard(HttpResponseMessage res, string what)
        => Assert.True(res.StatusCode != HttpStatusCode.BadRequest,
            $"{what} should get past the guard, got 400");

    // ---- maxBracket: the scale is 1..5 ----

    [Theory]
    [InlineData("/api/commanders/discover?maxBracket={0}")]
    [InlineData("/api/commanders/xyris/build-deck?totalBudgetEur=50&maxBracket={0}")]
    [InlineData("/api/commanders/xyris/build-deck/export?totalBudgetEur=50&maxBracket={0}")]
    public async Task A_bracket_outside_one_to_five_is_refused(string template)
    {
        foreach (var bad in new[] { "0", "6", "-1", "99" })
            AssertRejected(await Client.GetAsync(string.Format(template, bad)),
                $"maxBracket={bad}");
    }

    [Theory]
    // The two ends of the scale are the two values most likely to be excluded by
    // an off-by-one, and both are legal.
    [InlineData(1)]
    [InlineData(5)]
    public async Task The_ends_of_the_bracket_scale_are_accepted(int bracket)
        => AssertPastTheGuard(
            await Client.GetAsync($"/api/commanders/xyris/build-deck?totalBudgetEur=50&maxBracket={bracket}"),
            $"maxBracket={bracket}");

    // ---- budgets: strictly positive ----

    [Theory]
    [InlineData("/api/commanders/xyris/build-deck?totalBudgetEur={0}")]
    [InlineData("/api/commanders/xyris/build-deck/options?totalBudgetEur={0}")]
    [InlineData("/api/commanders/xyris/build-deck/export?totalBudgetEur={0}")]
    public async Task A_budget_of_zero_or_less_is_refused(string template)
    {
        foreach (var bad in new[] { "0", "-1", "-0.01" })
            AssertRejected(await Client.GetAsync(string.Format(template, bad)), $"budget={bad}");
    }

    [Fact]
    public async Task The_smallest_positive_budget_is_accepted()
        // Strictly greater than zero, so one cent is the first legal value.
        => AssertPastTheGuard(
            await Client.GetAsync("/api/commanders/xyris/build-deck?totalBudgetEur=0.01"),
            "totalBudgetEur=0.01");

    [Fact]
    public async Task Discover_refuses_a_budget_of_zero_or_less()
    {
        foreach (var bad in new[] { "0", "-5" })
            AssertRejected(await Client.GetAsync($"/api/commanders/discover?maxBudgetEur={bad}"),
                $"maxBudgetEur={bad}");
    }

    // ---- the options grid's bracket list ----

    [Theory]
    [InlineData("0,3")]
    [InlineData("3,6")]
    [InlineData("abc")]
    [InlineData("3,abc")]
    public async Task An_unparseable_bracket_list_is_refused(string brackets)
        => AssertRejected(
            await Client.GetAsync(
                $"/api/commanders/xyris/build-deck/options?totalBudgetEur=50&brackets={brackets}"),
            $"brackets={brackets}");

    [Theory]
    [InlineData("2,3,4")]
    [InlineData("1")]
    [InlineData("5")]
    public async Task A_valid_bracket_list_binds(string brackets)
        => AssertPastTheGuard(
            await Client.GetAsync(
                $"/api/commanders/xyris/build-deck/options?totalBudgetEur=50&brackets={brackets}"),
            $"brackets={brackets}");

    // ---- required bodies ----

    [Theory]
    [InlineData("/api/decks/primer")]
    [InlineData("/api/decks/upgrade")]
    [InlineData("/api/decks/upgrade/export")]
    public async Task An_endpoint_that_needs_a_decklist_refuses_an_empty_one(string path)
    {
        foreach (var body in new object[]
                 {
                     new { deckList = "" },
                     new { deckList = "   " },
                     new { },
                 })
            AssertRejected(await Client.PostAsJsonAsync(path, body), $"{path} with {body}");
    }

    [Fact]
    public async Task Fitting_owned_cards_needs_a_list_and_some_cards()
    {
        // Either source of a list will do, so neither alone is the guard —
        // the pair is. Both halves are asserted because dropping one leaves an
        // endpoint that happily ranks a handful of cards against nothing.
        AssertRejected(await Client.PostAsJsonAsync("/api/decks/fit",
            new { deckList = "", ownedCards = new[] { "Sol Ring" } }), "no list and no saved deck");
        AssertRejected(await Client.PostAsJsonAsync("/api/decks/fit",
            new { deckList = "1 Sol Ring", ownedCards = Array.Empty<string>() }), "empty ownedCards");
        AssertRejected(await Client.PostAsJsonAsync("/api/decks/fit",
            new { deckList = "1 Sol Ring" }), "ownedCards missing entirely");
    }

    [Fact]
    public async Task A_saved_deck_id_stands_in_for_the_list()
        // The id need not exist — past the guard the service reports that in a
        // note. What matters here is that the guard does not demand a decklist
        // when an id is given, which is the whole point of taking an id.
        => AssertPastTheGuard(
            await Client.PostAsJsonAsync("/api/decks/fit",
                new { deckList = "", savedDeckId = "nope", ownedCards = new[] { "Sol Ring" } }),
            "savedDeckId with no deckList");

    [Fact]
    public async Task Saving_a_primer_needs_both_a_list_and_a_name()
    {
        AssertRejected(await Client.PostAsJsonAsync("/api/decks/primer/save",
            new { name = "x", deckList = "" }), "no deckList");
        AssertRejected(await Client.PostAsJsonAsync("/api/decks/primer/save",
            new { name = "", deckList = "1 Sol Ring" }), "no name");
    }

    [Fact]
    public async Task Verifying_candidates_needs_a_list_and_candidates()
    {
        AssertRejected(await Client.PostAsJsonAsync("/api/decks/verify-candidates",
            new { deckList = "", candidates = new[] { "Sol Ring" } }), "no deckList");
        AssertRejected(await Client.PostAsJsonAsync("/api/decks/verify-candidates",
            new { deckList = "1 Sol Ring", candidates = Array.Empty<string>() }), "no candidates");
    }

    [Fact]
    public async Task Applying_verdicts_needs_the_verdicts()
        => AssertRejected(await Client.PostAsJsonAsync("/api/decks/verify-candidates/apply",
            new { deckList = "1 Sol Ring", candidates = new[] { "Sol Ring" }, verdictsJson = "" }),
            "no verdictsJson");

    [Fact]
    public async Task Building_and_saving_needs_a_commander_and_a_budget()
    {
        AssertRejected(await Client.PostAsJsonAsync("/api/decks/build-and-save",
            new { commanderSlug = "", totalBudgetEur = 50 }), "no commanderSlug");
        AssertRejected(await Client.PostAsJsonAsync("/api/decks/build-and-save",
            new { commanderSlug = "xyris", totalBudgetEur = 0 }), "zero budget");
        AssertRejected(await Client.PostAsJsonAsync("/api/decks/build-and-save",
            new { commanderSlug = "xyris", totalBudgetEur = 50, maxBracket = 6 }), "bracket 6");
    }

    // ---- the ingest slug ----
    //
    // Only the refusals are exercised. Past the guard the endpoint calls EDHREC
    // and Scryfall for real, and IngestionOrchestrator is a concrete class with
    // no interface to substitute — so asserting the accepted side would mean a
    // network call in a test, which rule 04 calls intermittence contracted.
    // Testing the guard is the part that belongs to the controller anyway.

    [Fact]
    public async Task A_slug_with_a_space_is_refused_before_any_work()
        => AssertRejected(
            await Client.PostAsync("/api/commanders/has%20space/ingest", null),
            "slug 'has space'");

    [Fact]
    public async Task A_slug_past_the_length_limit_is_refused()
        // The guard is `> 120`; 121 is the first value it refuses. The last
        // accepted value, 120, is not asserted here for the reason above.
        => AssertRejected(
            await Client.PostAsync($"/api/commanders/{new string('a', 121)}/ingest", null),
            "121-character slug");

    [Fact]
    public async Task An_empty_slug_does_not_reach_the_controller_at_all()
    {
        // The guard checks for it, but an empty segment cannot match {slug} —
        // the route simply does not resolve. Named rather than left looking
        // like coverage the guard does not have.
        var res = await Client.PostAsync("/api/commanders//ingest", null);
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }
}
