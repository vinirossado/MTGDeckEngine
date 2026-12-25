import { groupByCommander, versionLabel } from './saved-decks';
import type { SavedDeckSummary } from './api/api.types';

const deck = (over: Partial<SavedDeckSummary> = {}): SavedDeckSummary => ({
  id: 'id-1',
  name: 'Choco, Seeker of Paradise — EUR 300',
  commanderSlug: 'choco-seeker-of-paradise',
  commanderName: 'Choco, Seeker of Paradise',
  totalPriceEur: 298.57,
  cardCount: 99,
  savedAt: '2026-12-25T11:07:00Z',
  bracketLevel: 4,
  bracketLabel: 'High-Power',
  budgetEur: 300,
  ...over,
}) as SavedDeckSummary;

describe('groupByCommander', () => {
  it('returns nothing for nothing', () => expect(groupByCommander([])).toEqual([]));

  it('puts every version of one commander in one group', () => {
    const groups = groupByCommander([
      deck({ id: 'a', budgetEur: 600 }),
      deck({ id: 'b', budgetEur: 120 }),
      deck({ id: 'c', budgetEur: 300 }),
    ]);

    expect(groups.length).toBe(1);
    expect(groups[0].decks.map((d) => d.id)).toEqual(['a', 'b', 'c']);
  });

  it('keeps commanders apart', () => {
    const groups = groupByCommander([
      deck({ id: 'a' }),
      deck({ id: 'b', commanderSlug: 'teval-the-balanced-scale', commanderName: 'Teval, the Balanced Scale' }),
    ]);

    expect(groups.map((g) => g.slug))
      .toEqual(['choco-seeker-of-paradise', 'teval-the-balanced-scale']);
  });

  it('orders commanders by their most recent save, not alphabetically', () => {
    // The API returns newest-first, so the first row of each group decides.
    // The commander being worked on is the one you want at the top.
    const groups = groupByCommander([
      deck({ id: 'a', commanderSlug: 'zzz', commanderName: 'Zzz' }),
      deck({ id: 'b', commanderSlug: 'aaa', commanderName: 'Aaa' }),
    ]);

    expect(groups.map((g) => g.slug)).toEqual(['zzz', 'aaa']);
  });

  it('heads the group with the printed name', () =>
    expect(groupByCommander([deck()])[0].name).toBe('Choco, Seeker of Paradise'));

  it('heads a double-faced commander with its front face', () =>
    // Stored under Scryfall's full name, and for Neriv both halves are called
    // the same thing, so the header read it twice.
    expect(groupByCommander([deck({
      commanderSlug: 'neriv-heart-of-the-storm',
      commanderName: 'Neriv, Heart of the Storm // Neriv, Heart of the Storm',
    })])[0].name).toBe('Neriv, Heart of the Storm'));

  it('falls back to the slug when no version carries a name', () =>
    expect(groupByCommander([deck({ commanderName: null })])[0].name)
      .toBe('choco-seeker-of-paradise'));

  it('takes the name from a later version when the first has none', () =>
    // Decks saved before the display name was stored carry only a slug, and one
    // old version should not leave the whole group headed by a slug.
    expect(groupByCommander([
      deck({ id: 'old', commanderName: null }),
      deck({ id: 'new', commanderName: 'Choco, Seeker of Paradise' }),
    ])[0].name).toBe('Choco, Seeker of Paradise'));

  it('loses no deck', () => {
    const decks = [deck({ id: 'a' }), deck({ id: 'b', commanderSlug: 'x' }), deck({ id: 'c' })];

    expect(groupByCommander(decks).reduce((n, g) => n + g.decks.length, 0)).toBe(3);
  });
});

describe('versionLabel', () => {
  it('leads with the budget, which is what makes it a version', () =>
    expect(versionLabel(deck())).toBe('€300 budget · €298.57 spent · 99 cards · B4'));

  it('leaves the budget out when a deck was saved without one', () =>
    // A pasted list has no budget; printing "€0 budget" would be a claim.
    expect(versionLabel(deck({ budgetEur: null }))).toBe('€298.57 spent · 99 cards · B4'));

  it('leaves the bracket out when it is unknown', () =>
    expect(versionLabel(deck({ bracketLevel: null })))
      .toBe('€300 budget · €298.57 spent · 99 cards'));

  it('rounds the budget but not the spend', () =>
    // The budget is a round figure you typed; the spend is measured, and the
    // cents are how two versions at the same budget differ.
    expect(versionLabel(deck({ budgetEur: 299.5, totalPriceEur: 298.57 })))
      .toContain('€300 budget · €298.57 spent'));
});
