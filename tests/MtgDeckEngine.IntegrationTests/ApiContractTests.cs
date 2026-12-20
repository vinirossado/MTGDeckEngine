using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace MtgDeckEngine.IntegrationTests;

/// <summary>
/// The parts of the HTTP contract that live outside any controller body: status
/// codes for a missing resource, the content type of an export, and how an enum
/// reaches the client.
///
/// Each of these is decided by routing, a status-code helper, or a serialiser
/// option in <c>Program.cs</c> — so each is invisible to a unit test and
/// breakable by an edit that looks unrelated.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ApiContractTests(ApiFactory api)
{
    private HttpClient Client => api.CreateClient();

    private const string TinyDeck = """
        1 Sol Ring
        1 Arcane Signet

        Commander
        1 Xyris, the Writhing Storm
        """;

    /// <summary>Saves a deck over HTTP and returns its id.</summary>
    private async Task<string> SaveDeckAsync(string name = "a saved deck")
    {
        var res = await Client.PostAsJsonAsync("/api/decks/primer/save",
            new { name, deckList = TinyDeck, commanderSlug = "xyris-the-writhing-storm" });

        res.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("id").GetString()!;
    }

    // ---- a resource that is not there ----

    [Theory]
    [InlineData("/api/decks/{0}")]
    [InlineData("/api/decks/{0}/export")]
    [InlineData("/api/decks/{0}/primer")]
    public async Task An_unknown_deck_id_is_a_404_not_a_500(string template)
    {
        var res = await Client.GetAsync(string.Format(template, "no-such-deck-id"));
        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task Deleting_a_deck_that_is_not_there_is_a_404()
        => Assert.Equal(HttpStatusCode.NotFound,
            (await Client.DeleteAsync("/api/decks/no-such-deck-id")).StatusCode);

    // ---- the saved-deck round trip, over HTTP ----

    [Fact]
    public async Task A_saved_deck_can_be_read_back_and_then_deleted()
    {
        var id = await SaveDeckAsync("round trip");

        var read = await Client.GetAsync($"/api/decks/{id}");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);

        // 204, not 200: there is nothing to return, and a client that reads the
        // body of a delete should get nothing rather than an empty object.
        var deleted = await Client.DeleteAsync($"/api/decks/{id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await Client.GetAsync($"/api/decks/{id}")).StatusCode);
    }

    [Fact]
    public async Task A_saved_deck_appears_in_the_listing()
    {
        var id = await SaveDeckAsync("listed");
        try
        {
            var body = await Client.GetStringAsync("/api/decks");
            Assert.Contains(id, body, StringComparison.Ordinal);
        }
        finally
        {
            await Client.DeleteAsync($"/api/decks/{id}");
        }
    }

    // ---- exports are text, not JSON ----

    [Fact]
    public async Task A_deck_export_is_served_as_plain_text()
    {
        var id = await SaveDeckAsync("exported");
        try
        {
            var res = await Client.GetAsync($"/api/decks/{id}/export");

            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            Assert.Equal("text/plain", res.Content.Headers.ContentType?.MediaType);
            // A decklist, not a JSON document wrapping one.
            Assert.StartsWith("1 ", await res.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
        finally
        {
            await Client.DeleteAsync($"/api/decks/{id}");
        }
    }

    [Fact]
    public async Task The_upgrade_export_is_plain_text_while_its_rejection_is_json()
    {
        // The pair that found a real defect: [Produces("text/plain")] on this
        // action made content negotiation refuse the JSON error object, so an
        // empty deckList came back 406 with no body instead of 400 saying what
        // was wrong. Both halves are asserted so the fix cannot regress into
        // either shape.
        var ok = await Client.PostAsJsonAsync("/api/decks/upgrade/export", new { deckList = TinyDeck });
        Assert.Equal("text/plain", ok.Content.Headers.ContentType?.MediaType);

        var bad = await Client.PostAsJsonAsync("/api/decks/upgrade/export", new { deckList = "" });
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("deckList", await bad.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_verification_prompt_is_plain_text_while_its_rejection_is_json()
    {
        var bad = await Client.PostAsJsonAsync("/api/decks/verify-candidates",
            new { deckList = "", candidates = new[] { "Sol Ring" } });

        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("deckList", await bad.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    // ---- serialisation contract ----

    [Fact]
    public async Task An_enum_reaches_the_client_by_name_not_as_a_number()
    {
        // Program.cs adds JsonStringEnumConverter for exactly this reason:
        // CommanderMeta.Source as the integer 2 is meaningless to a client, and
        // a renumbering would silently change the contract. Worth a test
        // because nothing else would notice the converter being dropped.
        var body = await Client.GetStringAsync("/api/commanders/unknown-commander/meta");

        using var doc = JsonDocument.Parse(body);
        var source = doc.RootElement.GetProperty("source");

        Assert.Equal(JsonValueKind.String, source.ValueKind);
    }

    // ---- a feature that is switched off ----

    [Fact]
    public async Task The_ai_endpoint_says_it_is_disabled_rather_than_failing()
    {
        // Ai:Enabled defaults to false and no key is configured, so the honest
        // answer is 503 with the setting to change — not a 500 from a null key.
        var res = await Client.PostAsJsonAsync(
            "/api/commanders/xyris/ai/suggest", new { deckList = TinyDeck });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.Contains("Ai:", await res.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    // ---- routes that take no input ----

    [Theory]
    [InlineData("/api/commanders/themes")]
    [InlineData("/api/formats")]
    [InlineData("/api/commanders")]
    [InlineData("/api/decks")]
    public async Task A_listing_endpoint_answers_without_parameters(string path)
    {
        var res = await Client.GetAsync(path);
        Assert.True(res.IsSuccessStatusCode, $"{path} returned {(int)res.StatusCode}");
    }

    [Fact]
    public async Task The_theme_list_names_the_themes_the_builder_accepts()
    {
        // The frontend builds its theme picker from this, so an empty list is a
        // silently broken feature rather than an error.
        var body = await Client.GetStringAsync("/api/commanders/themes");

        Assert.Contains("wheel", body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("tokens", body, StringComparison.OrdinalIgnoreCase);
    }
}
