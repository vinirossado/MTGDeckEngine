using MtgDeckEngine.Core.Models;
using MtgDeckEngine.Graph;
using MtgDeckEngine.Graph.Repositories;
using Xunit;

namespace MtgDeckEngine.UnitTests;

/// <summary>
/// The store exists because a verdict used to live exactly as long as one HTTP
/// call. These cover what has to survive the round trip, and the one thing that
/// must never cross it: another deck.
/// </summary>
public class DeckVerdictStoreTests
{
    private const string Deck = "deck-a";

    private static DeckVerdictStore New(out InMemoryGraphRepository repo)
    {
        repo = new InMemoryGraphRepository();
        return new DeckVerdictStore(repo);
    }

    private static DeckVerdictStore New() => New(out _);

    private static CandidateVerdict Verdict(
        string card = "Mox Jasper",
        string verdict = "reject",
        string evidence = "Activate only if you control a Dragon",
        bool producesMana = false,
        int? castableByTurn = 1,
        string? duplicates = null,
        params string[] missing)
        => new(card, producesMana, castableByTurn, duplicates, missing, verdict, evidence);

    // ---- the invariant: a verdict belongs to one deck ----

    [Fact]
    public async Task A_verdict_stored_for_one_deck_does_not_load_for_another()
    {
        // Mox Amber is dead in a colourless list and live in one with six
        // legendary creatures. The same card, the same quote, opposite answers —
        // which is only coherent while a verdict stays bound to its deck.
        var store = New();
        await store.SaveAsync("colourless-deck", [Verdict("Mox Amber", "reject",
            "among legendary creatures and planeswalkers you control")]);

        Assert.Empty(await store.LoadAsync("temur-deck"));
        Assert.Single(await store.LoadAsync("colourless-deck"));
    }

    // ---- round trip ----

    [Fact]
    public async Task Every_field_survives_the_round_trip()
    {
        var store = New();
        var original = Verdict(
            card: "Jace, the Living Guildpact",
            verdict: "reject",
            evidence: "Each player shuffles their hand and graveyard into their library.",
            producesMana: false,
            castableByTurn: 4,
            duplicates: "wheel",
            missing: ["eight loyalty", "four turns after it resolves"]);

        await store.SaveAsync(Deck, [original]);
        var loaded = Assert.Single(await store.LoadAsync(Deck));

        Assert.Equal(original.Card, loaded.Card);
        Assert.Equal(original.Verdict, loaded.Verdict);
        Assert.Equal(original.EvidenceFromOracleText, loaded.EvidenceFromOracleText);
        Assert.Equal(original.ProducesManaInThisDeck, loaded.ProducesManaInThisDeck);
        Assert.Equal(original.CastableByTurn, loaded.CastableByTurn);
        Assert.Equal(original.DuplicatesExistingRole, loaded.DuplicatesExistingRole);
        Assert.Equal(original.RequiresMissingEnabler.Order(), loaded.RequiresMissingEnabler.Order());
    }

    [Theory]
    // the boundary the GROUP_CONCAT exists for: one enabler must not be split,
    // and several must not each produce their own copy of the verdict
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public async Task Any_number_of_missing_enablers_yields_exactly_one_verdict(int count)
    {
        var store = New();
        var missing = Enumerable.Range(1, count).Select(i => $"enabler number {i}").ToArray();

        await store.SaveAsync(Deck, [Verdict(missing: missing)]);
        var loaded = Assert.Single(await store.LoadAsync(Deck));

        Assert.Equal(count, loaded.RequiresMissingEnabler.Count);
    }

    [Fact]
    public async Task An_absent_turn_and_role_come_back_absent_rather_than_defaulted()
    {
        var store = New();
        await store.SaveAsync(Deck, [Verdict(castableByTurn: null, duplicates: null)]);

        var loaded = Assert.Single(await store.LoadAsync(Deck));
        Assert.Null(loaded.CastableByTurn);
        Assert.Null(loaded.DuplicatesExistingRole);
    }

    [Theory]
    [InlineData("keep")]
    [InlineData("reject")]
    [InlineData("unsure")]
    public async Task Each_standing_survives(string standing)
    {
        var store = New();
        await store.SaveAsync(Deck, [Verdict(verdict: standing)]);
        Assert.Equal(standing, Assert.Single(await store.LoadAsync(Deck)).Verdict);
    }

    // ---- accumulation, which is the whole point ----

    [Fact]
    public async Task A_second_review_of_other_cards_adds_to_the_first()
    {
        var store = New();
        await store.SaveAsync(Deck, [Verdict("Mox Jasper")]);
        await store.SaveAsync(Deck, [Verdict("Fungal Reaches", evidence: "Put a storage counter on this land")]);

        Assert.Equal(["Fungal Reaches", "Mox Jasper"],
            (await store.LoadAsync(Deck)).Select(v => v.Card).Order());
    }

    [Fact]
    public async Task Reviewing_the_same_card_again_replaces_the_earlier_reading()
    {
        var store = New();
        await store.SaveAsync(Deck, [Verdict("Mox Amber", "reject",
            "among legendary creatures and planeswalkers you control")]);
        await store.SaveAsync(Deck, [Verdict("Mox Amber", "unsure",
            "among legendary creatures and planeswalkers you control")]);

        var loaded = Assert.Single(await store.LoadAsync(Deck));
        Assert.Equal("unsure", loaded.Verdict);
    }

    [Fact]
    public async Task Storing_nothing_writes_nothing()
    {
        var store = New(out var repo);
        Assert.Equal(0, await store.SaveAsync(Deck, []));

        var all = await repo.QueryAsync("SELECT * WHERE { GRAPH ?g { ?s ?p ?o } }", default);
        Assert.Empty(all);
    }

    [Fact]
    public async Task A_deck_with_no_review_loads_empty()
        => Assert.Empty(await New().LoadAsync("never-reviewed"));

    // ---- delete ----

    [Fact]
    public async Task Deleting_a_decks_verdicts_leaves_another_decks_alone()
    {
        var store = New();
        await store.SaveAsync("keep-me", [Verdict()]);
        await store.SaveAsync("drop-me", [Verdict()]);

        await store.DeleteForDeckAsync("drop-me");

        Assert.Empty(await store.LoadAsync("drop-me"));
        Assert.Single(await store.LoadAsync("keep-me"));
    }

    [Fact]
    public async Task Deleting_verdicts_for_a_deck_that_has_none_is_harmless()
    {
        var store = New();
        await store.DeleteForDeckAsync("never-existed");
        Assert.Empty(await store.LoadAsync("never-existed"));
    }
}
