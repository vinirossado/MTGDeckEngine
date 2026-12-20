using MtgDeckEngine.Core;
using MtgDeckEngine.Core.Brackets;
using MtgDeckEngine.Core.Models;
using MtgDeckEngine.Graph;
using Xunit;

namespace MtgDeckEngine.IntegrationTests;

/// <summary>
/// Saving and deleting a deck against the store that broke it.
///
/// <c>SavedDeckServiceTests</c> in the unit suite carries this comment on its
/// own delete test: the earlier single-pattern form "cross-multiplied the deck's
/// own triples by every slot triple by every reason triple — ~5,000 solutions
/// for a 99-card deck — and the store silently dropped the tail… but Leviathan
/// evaluates the same query fully, so this test passed against the broken form
/// too. Catching that regression needs a Fuseki-backed integration test."
///
/// This is that test. It is the clearest example in the repository of a unit
/// test that cannot fail for the reason it was written.
/// </summary>
[Collection(FusekiCollection.Name)]
public sealed class SavedDeckIntegrationTests(FusekiFixture fuseki)
{
    private const string Slug = "xyris-the-writhing-storm";

    private static IReadOnlyList<CardRecommendation> Cards(int n) =>
        Enumerable.Range(0, n)
            .Select(i => new CardRecommendation(
                $"oracle-{i:D4}", $"Card {i}", "Creatures", null, null, 1.5m))
            .ToList();

    private static DeckBracket Bracket() => new(
        Level:             3,
        Label:             "Clash",
        GameChangerCount:  2,
        GameChangersFound: ["Rhystic Study", "Mystical Tutor"],
        HasMassLandDenial: false,
        HasExtraTurns:     true,
        Reasons:
        [
            "2 Game Changer(s): Mystical Tutor, Rhystic Study.",
            "Contains extra-turn effects.",
        ],
        IsEstimate: false);

    private async Task<(SavedDeckService Decks, DeckVerdictStore Verdicts)> StartAsync()
    {
        Skip.If(fuseki.SkipReason is not null, fuseki.SkipReason);
        await fuseki.ClearAsync();

        var repo = fuseki.NewRepository();
        var verdicts = new DeckVerdictStore(repo);
        return (new SavedDeckService(repo, verdicts), verdicts);
    }

    private Task<int> TriplesInSavedGraphAsync() =>
        fuseki.CountAsync($"GRAPH <{MtgVocab.SavedDecksGraphUri()}> {{ ?s ?p ?o }}");

    // ---- the regression the unit suite cannot catch ----

    [SkippableFact]
    public async Task Deleting_a_ninety_nine_card_deck_leaves_nothing_behind()
    {
        // 99 cards and two bracket reasons is the shape that cross-multiplied:
        // one pattern with two OPTIONALs produced thousands of solutions and the
        // tail was dropped, leaving the last slots and the deck's own
        // hasBudgetEur in the graph.
        var (decks, _) = await StartAsync();

        var saved = await decks.SaveAsync(
            "full", Slug, Cards(99), Bracket(), "notes", 250m);

        Assert.True(await TriplesInSavedGraphAsync() > 99);
        Assert.True(await decks.DeleteAsync(saved.Id));

        Assert.Equal(0, await TriplesInSavedGraphAsync());
    }

    [SkippableFact]
    public async Task A_saved_deck_reads_back_with_every_field_it_was_given()
    {
        var (decks, _) = await StartAsync();

        var saved = await decks.SaveAsync(
            "A Cobra vai fumar", Slug, Cards(99), Bracket(),
            notes: "wheels and tokens", budgetEur: 300m,
            commanderName: "Xyris, the Writhing Storm",
            primer: "Turn one: land, Sol Ring.");

        var read = await decks.GetAsync(saved.Id);

        Assert.NotNull(read);
        Assert.Equal("A Cobra vai fumar", read.Name);
        Assert.Equal(99, read.Cards.Count);
        Assert.Equal("wheels and tokens", read.Notes);
        Assert.Equal("Turn one: land, Sol Ring.", read.Primer);
        Assert.Equal(300m, read.BudgetEur);
        Assert.Equal("Xyris, the Writhing Storm", read.CommanderName);
        Assert.Equal(3, read.Bracket!.Level);
        Assert.Equal(2, read.Bracket.Reasons.Count);
        Assert.Equal(["Mystical Tutor", "Rhystic Study"], read.Bracket.GameChangersFound.Order());
    }

    [SkippableFact]
    public async Task Re_saving_under_the_same_id_replaces_the_card_list_rather_than_adding_to_it()
    {
        // The triples are additive, so without the delete-first the old slots
        // sit alongside the new ones and the deck reads back with 198 cards.
        var (decks, _) = await StartAsync();

        var saved = await decks.SaveAsync("v1", Slug, Cards(99), Bracket(), null, null);
        await decks.SaveAsync("v2", Slug, Cards(40), Bracket(), null, null, id: saved.Id);

        var read = await decks.GetAsync(saved.Id);
        Assert.Equal("v2", read!.Name);
        Assert.Equal(40, read.Cards.Count);
    }

    // ---- verdicts, which the unit suite only exercises in memory ----

    [SkippableFact]
    public async Task A_verdict_round_trips_through_the_real_store()
    {
        // GROUP_CONCAT is the reason this is worth running against Jena: the
        // unit test proves the query is correct SPARQL, not that Jena's
        // aggregate returns the separator this code splits on.
        var (decks, verdicts) = await StartAsync();
        var saved = await decks.SaveAsync("d", Slug, Cards(10), null, null, null);

        await verdicts.SaveAsync(saved.Id, [new CandidateVerdict(
            Card: "Mox Jasper",
            ProducesManaInThisDeck: false,
            CastableByTurn: 1,
            DuplicatesExistingRole: "fast mana",
            RequiresMissingEnabler: ["a Dragon", "which this deck runs none of"],
            Verdict: "reject",
            EvidenceFromOracleText: "Activate only if you control a Dragon")]);

        var loaded = Assert.Single(await verdicts.LoadAsync(saved.Id));

        Assert.Equal("Mox Jasper", loaded.Card);
        Assert.Equal("reject", loaded.Verdict);
        Assert.Equal("Activate only if you control a Dragon", loaded.EvidenceFromOracleText);
        Assert.False(loaded.ProducesManaInThisDeck);
        Assert.Equal(1, loaded.CastableByTurn);
        Assert.Equal("fast mana", loaded.DuplicatesExistingRole);
        Assert.Equal(2, loaded.RequiresMissingEnabler.Count);
    }

    [SkippableFact]
    public async Task Re_saving_a_deck_keeps_its_review_and_deleting_it_does_not()
    {
        // The two lifetimes, against the real store: build-and-save rewrites the
        // same id on every build and must not wipe the review, while deleting
        // the deck must take the verdict nodes with it — they point at the deck
        // rather than hanging off it, so nothing else would reach them.
        var (decks, verdicts) = await StartAsync();
        var saved = await decks.SaveAsync("v1", Slug, Cards(10), null, null, null);

        await verdicts.SaveAsync(saved.Id, [new CandidateVerdict(
            "Fungal Reaches", true, 1, null, ["storage counters"], "reject",
            "Put a storage counter on this land")]);

        await decks.SaveAsync("v2", Slug, Cards(12), null, null, null, id: saved.Id);
        Assert.Single(await verdicts.LoadAsync(saved.Id));

        await decks.DeleteAsync(saved.Id);
        Assert.Empty(await verdicts.LoadAsync(saved.Id));
        Assert.Equal(0, await TriplesInSavedGraphAsync());
    }

    [SkippableFact]
    public async Task Verdicts_for_one_deck_never_load_for_another()
    {
        var (decks, verdicts) = await StartAsync();
        var a = await decks.SaveAsync("a", Slug, Cards(5), null, null, null);
        var b = await decks.SaveAsync("b", Slug, Cards(5), null, null, null);

        await verdicts.SaveAsync(a.Id, [new CandidateVerdict(
            "Mox Amber", true, 1, null, [], "keep",
            "among legendary creatures and planeswalkers you control")]);

        Assert.Single(await verdicts.LoadAsync(a.Id));
        Assert.Empty(await verdicts.LoadAsync(b.Id));
    }

    [SkippableFact]
    public async Task Listing_returns_saved_decks_newest_first()
    {
        var (decks, _) = await StartAsync();

        var first = await decks.SaveAsync("older", Slug, Cards(5), null, null, null);
        await Task.Delay(1100);   // hasSavedAt has second resolution in the store
        var second = await decks.SaveAsync("newer", Slug, Cards(5), null, null, null);

        var all = await decks.ListAsync(null);
        Assert.Equal([second.Id, first.Id], all.Select(d => d.Id));
    }
}
