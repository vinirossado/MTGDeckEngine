using MtgDeckEngine.Core;
using MtgDeckEngine.Core.Interfaces;
using MtgDeckEngine.Core.Models;
using MtgDeckEngine.Graph;
using MtgDeckEngine.Graph.Repositories;
using Xunit;

namespace MtgDeckEngine.UnitTests;

public class SavedDeckServiceTests
{
    private const string Slug = "xyris-the-writhing-storm";

    // The real store over the same repo, not a stub: deleting a deck must
    // cascade to its verdict nodes, and a stub would let that regress silently.
    private static SavedDeckService NewService(IGraphRepository? repo = null)
    {
        repo ??= new InMemoryGraphRepository();
        return new SavedDeckService(repo, new DeckVerdictStore(repo));
    }

    private static IReadOnlyList<CardRecommendation> Cards(int n = 3) =>
        Enumerable.Range(0, n)
            .Select(i => new CardRecommendation($"o{i}", $"Card {i}", "Creatures", null, null, 1.5m))
            .ToList();

    private static DeckBracket Bracket() => new(
        Level:             3,
        Label:             "Upgraded",
        GameChangerCount:  2,
        GameChangersFound: ["Rhystic Study", "Mystical Tutor"],
        HasMassLandDenial: false,
        HasExtraTurns:     true,
        Reasons:
        [
            "Commander Spellbook bracket tag 'P' -> Upgraded.",
            "2 Game Changer(s): Mystical Tutor, Rhystic Study.",
            "Contains extra-turn effects.",
        ],
        IsEstimate: false);

    [Fact]
    public async Task Bracket_reasoning_survives_a_save_and_reload()
    {
        // The whole point: reopening a saved deck must explain *why* it is
        // Bracket 3, not just assert the number.
        var svc = NewService();
        var saved = await svc.SaveAsync("My brew", Slug, Cards(), Bracket(), null, 100m);

        var loaded = await svc.GetAsync(saved.Id);

        Assert.NotNull(loaded);
        var b = Assert.IsType<DeckBracket>(loaded!.Bracket);
        Assert.Equal(3, b.Level);
        Assert.Equal("Upgraded", b.Label);
        Assert.False(b.IsEstimate);
        Assert.False(b.HasMassLandDenial);
        Assert.True(b.HasExtraTurns);
        Assert.Equal(2, b.GameChangerCount);
        Assert.Equal(["Mystical Tutor", "Rhystic Study"], b.GameChangersFound);
        Assert.Equal(Bracket().Reasons, b.Reasons);
    }

    [Fact]
    public async Task Reasons_come_back_in_the_order_they_were_written()
    {
        // RDF has no ordering, so the reasons are ordinal-tagged. Use text that
        // sorts differently from its intended order to catch an accidental
        // alphabetical read.
        var bracket = Bracket() with { Reasons = ["zebra first", "alpha second", "middle third"] };
        var svc = NewService();
        var saved = await svc.SaveAsync("ordered", Slug, Cards(), bracket, null, null);

        var loaded = await svc.GetAsync(saved.Id);

        Assert.Equal(["zebra first", "alpha second", "middle third"], loaded!.Bracket!.Reasons);
    }

    [Fact]
    public async Task Repeated_cards_round_trip_as_separate_copies()
    {
        // A basic-land manabase is many copies of one name; RDF has no multiset,
        // so each copy needs its own slot or they collapse into one.
        var cards = Enumerable.Repeat(
            new CardRecommendation("island", "Island", "Lands", null, null, 0m), 12).ToList();
        var svc = NewService();
        var saved = await svc.SaveAsync("basics", Slug, cards, null, null, null);

        var loaded = await svc.GetAsync(saved.Id);

        Assert.Equal(12, loaded!.Cards.Count);
        Assert.All(loaded.Cards, c => Assert.Equal("Island", c.Name));
    }

    [Fact]
    public async Task A_deck_saved_without_a_bracket_loads_without_one()
    {
        var svc = NewService();
        var saved = await svc.SaveAsync("no bracket", Slug, Cards(), null, null, null);

        var loaded = await svc.GetAsync(saved.Id);

        Assert.NotNull(loaded);
        Assert.Null(loaded!.Bracket);
    }

    [Fact]
    public async Task Deleting_a_deck_leaves_the_others_intact()
    {
        var svc = NewService();
        var keep = await svc.SaveAsync("keep", Slug, Cards(), Bracket(), null, null);
        var drop = await svc.SaveAsync("drop", Slug, Cards(), Bracket(), null, null);

        Assert.True(await svc.DeleteAsync(drop.Id));

        Assert.Null(await svc.GetAsync(drop.Id));
        var survivor = await svc.GetAsync(keep.Id);
        Assert.NotNull(survivor);
        // The surviving deck keeps its reasoning — the delete must not have
        // taken the shared-graph reason nodes with it.
        Assert.Equal(Bracket().Reasons, survivor!.Bracket!.Reasons);
    }

    [Fact]
    public async Task Deleting_a_full_size_deck_leaves_nothing_behind()
    {
        // Guards that a delete removes all three node kinds — the deck, its 99
        // slots, and its bracket-reason nodes — leaving the graph empty.
        //
        // NOTE: this does NOT reproduce the bug that motivated it. The delete
        // used to cross-multiply the deck's triples by every slot triple by
        // every reason triple; against Fuseki the resulting solution set was
        // truncated and the tail survived, but Leviathan (in-memory) evaluates
        // the same query fully, so this test passed against the broken form
        // too. Catching that regression needs a Fuseki-backed integration test.
        var repo = new InMemoryGraphRepository();
        var svc = NewService(repo);
        var saved = await svc.SaveAsync("full", Slug, Cards(99), Bracket(), "notes", 250m);

        Assert.True(await svc.DeleteAsync(saved.Id));

        var remaining = await repo.QueryAsync(
            $"SELECT (COUNT(*) AS ?n) WHERE {{ GRAPH <{MtgVocab.SavedDecksGraphUri()}> {{ ?s ?p ?o }} }}",
            default);
        var n = int.Parse(((VDS.RDF.ILiteralNode)remaining.First()["n"]).Value);
        Assert.Equal(0, n);
    }

    [Fact]
    public async Task Deleting_an_unknown_id_reports_false()
    {
        Assert.False(await NewService().DeleteAsync("does-not-exist"));
    }

    [Fact]
    public async Task Listing_surfaces_the_bracket_level_and_budget()
    {
        var svc = NewService();
        await svc.SaveAsync("listed", Slug, Cards(), Bracket(), null, 250m);

        var row = Assert.Single(await svc.ListAsync());
        Assert.Equal("listed", row.Name);
        Assert.Equal(Slug, row.CommanderSlug);
        Assert.Equal(3, row.BracketLevel);
        Assert.Equal(250m, row.BudgetEur);
    }

    [Fact]
    public async Task Round_trips_the_primer()
    {
        // The read query projects its variables explicitly, so a field bound by
        // an OPTIONAL but absent from the SELECT comes back null with no error.
        // That is how this one shipped: saved correctly, read back empty.
        const string primer = "## How do we win?\n- Basalt Monolith + Rings of Brighthearth";
        var svc = NewService();

        var saved = await svc.SaveAsync(
            "with primer", Slug, Cards(), Bracket(), null, null, null, primer);
        var reloaded = await svc.GetAsync(saved.Id);

        Assert.Equal(primer, saved.Primer);
        Assert.Equal(primer, reloaded!.Primer);
    }

    [Fact]
    public async Task A_deck_with_no_primer_reads_back_null()
    {
        var svc = NewService();
        var saved = await svc.SaveAsync("no primer", Slug, Cards(), Bracket(), null, null);

        Assert.Null((await svc.GetAsync(saved.Id))!.Primer);
    }

    [Fact]
    public async Task Saving_with_an_id_overwrites_instead_of_minting_a_new_one()
    {
        // The id is what a phone bookmarks. An edit that changes it breaks
        // every link to the deck, silently.
        var svc = NewService();
        var first = await svc.SaveAsync("v1", Slug, Cards(), Bracket(), null, null, null, "primer v1");

        var second = await svc.SaveAsync(
            "v2", Slug, Cards(), Bracket(), null, null, null, "primer v2", first.Id);

        Assert.Equal(first.Id, second.Id);

        var reloaded = await svc.GetAsync(first.Id);
        Assert.Equal("v2", reloaded!.Name);
        Assert.Equal("primer v2", reloaded.Primer);
    }

    [Fact]
    public async Task Overwriting_does_not_leave_the_old_cards_behind()
    {
        // The triples are additive, so a re-save without a delete would stack
        // the new card slots on top of the old ones.
        var svc = NewService();
        var first = await svc.SaveAsync("v1", Slug, Cards(5), Bracket(), null, null);

        await svc.SaveAsync("v2", Slug, Cards(3), Bracket(), null, null, null, null, first.Id);

        Assert.Equal(3, (await svc.GetAsync(first.Id))!.Cards.Count);
    }

    // ---- the review and the list have different lifetimes ----

    [Fact]
    public async Task Re_saving_the_same_deck_keeps_the_review_done_on_it()
    {
        // build-and-save rewrites the same id on every build. If that cascaded
        // to verdicts, the next build would reinstate every card the review had
        // removed — which is the exact problem storing them was meant to fix.
        var repo = new InMemoryGraphRepository();
        var store = new DeckVerdictStore(repo);
        var svc = new SavedDeckService(repo, store);

        var saved = await svc.SaveAsync("v1", Slug, Cards(), Bracket(), null, null);
        await store.SaveAsync(saved.Id, [new CandidateVerdict(
            "Mox Jasper", false, 1, null, ["a Dragon"], "reject",
            "Activate only if you control a Dragon")]);

        await svc.SaveAsync("v2", Slug, Cards(5), Bracket(), null, null, id: saved.Id);

        Assert.Equal("v2", (await svc.GetAsync(saved.Id))!.Name);
        Assert.Single(await store.LoadAsync(saved.Id));
    }

    [Fact]
    public async Task Deleting_the_deck_takes_its_review_with_it()
    {
        // Verdict nodes point at the deck rather than hanging off it, so the
        // deck's own delete statements cannot reach them. Without an explicit
        // cascade they would outlive the deck they name.
        var repo = new InMemoryGraphRepository();
        var store = new DeckVerdictStore(repo);
        var svc = new SavedDeckService(repo, store);

        var saved = await svc.SaveAsync("doomed", Slug, Cards(), Bracket(), null, null);
        await store.SaveAsync(saved.Id, [new CandidateVerdict(
            "Mox Jasper", false, 1, null, [], "reject",
            "Activate only if you control a Dragon")]);

        Assert.True(await svc.DeleteAsync(saved.Id));
        Assert.Empty(await store.LoadAsync(saved.Id));
    }
}
