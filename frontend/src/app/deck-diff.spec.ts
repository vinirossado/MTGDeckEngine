import { diffDecks, diffValue } from './deck-diff';
import type { CardRecommendation, DeckBracket, SavedDeck } from './api/api.types';

const card = (name: string, priceEur: number | null = 1): CardRecommendation => ({
  oracleId: `oid-${name}`,
  name,
  category: null,
  inclusionPct: null,
  synergyScore: null,
  priceEur,
  topCutAppearances: null,
  imageUrl: null,
  typeLine: 'Artifact',
});

/** `copies` is spelled out so a test reads like the list it describes. */
const deck = (cards: CardRecommendation[], over: Partial<SavedDeck> = {}): SavedDeck => ({
  id: 'd',
  name: 'deck',
  commanderSlug: 'choco-seeker-of-paradise',
  totalPriceEur: cards.reduce((n, c) => n + (c.priceEur ?? 0), 0),
  cardCount: cards.length,
  savedAt: '2026-12-25T11:00:00Z',
  cards,
  bracket: null,
  notes: null,
  budgetEur: null,
  commanderName: 'Choco, Seeker of Paradise',
  ...over,
}) as SavedDeck;

const bracket = (level: number) => ({ level, label: 'x', gameChangerCount: 0, gameChangersFound: [], hasMassLandDenial: false, hasExtraTurns: false, reasons: [], isEstimate: true } as unknown as DeckBracket);

const names = (es: { name: string }[]) => es.map((e) => e.name);

describe('diffDecks', () => {
  it('reports nothing between two identical lists', () => {
    const d = diffDecks(deck([card('Sol Ring')]), deck([card('Sol Ring')]));

    expect(d.added).toEqual([]);
    expect(d.removed).toEqual([]);
    expect(d.sharedCopies).toBe(1);
  });

  it('reports a straight swap in both directions', () => {
    const d = diffDecks(deck([card('Sol Ring')]), deck([card('Mana Crypt')]));

    expect(names(d.added)).toEqual(['Mana Crypt']);
    expect(names(d.removed)).toEqual(['Sol Ring']);
    expect(d.sharedCopies).toBe(0);
  });

  // Quantity is the whole reason this is a multiset. A decklist repeats basics,
  // and a name-set diff reports no change where two copies were added.
  it('counts added copies of a card both lists already had', () => {
    const d = diffDecks(
      deck([card('Island'), card('Island')]),
      deck([card('Island'), card('Island'), card('Island')]),
    );

    expect(d.added).toEqual([jasmine.objectContaining({ name: 'Island', copies: 1 })]);
    expect(d.removed).toEqual([]);
    expect(d.sharedCopies).toBe(2);
  });

  it('counts removed copies the same way', () => {
    const d = diffDecks(
      deck([card('Island'), card('Island'), card('Island')]),
      deck([card('Island')]),
    );

    expect(d.removed).toEqual([jasmine.objectContaining({ name: 'Island', copies: 2 })]);
    expect(d.sharedCopies).toBe(1);
  });

  it('never reports a card on both sides at once', () => {
    // A net change is one direction. Twelve against ten is two added, not
    // twelve added and ten removed.
    const d = diffDecks(
      deck([card('Island'), card('Island')]),
      deck([card('Island'), card('Island'), card('Island')]),
    );

    expect(names(d.added).filter((n) => names(d.removed).includes(n))).toEqual([]);
  });

  it('orders by what the change costs, dearest first', () => {
    // The expensive swaps are the decision the budget made; cheap rows are
    // mostly basics shuffling.
    const d = diffDecks(
      deck([]),
      deck([card('Cheap', 0.1), card('Dear', 40), card('Middling', 5)]),
    );

    expect(names(d.added)).toEqual(['Dear', 'Middling', 'Cheap']);
  });

  it('weighs copies, not unit price, when ordering', () =>
    expect(names(diffDecks(
      deck([]),
      deck([card('Dear', 9), card('Many', 5), card('Many', 5)]),
    ).added)).toEqual(['Many', 'Dear']));

  it('breaks an equal-cost tie by name so two runs agree', () =>
    expect(names(diffDecks(deck([]), deck([card('Zzz', 1), card('Aaa', 1)])).added))
      .toEqual(['Aaa', 'Zzz']));

  it('treats an unpriced card as costing nothing to order by, not as free', () => {
    // It sorts last, but its price stays null so the value total cannot count
    // it as zero euros of real cards.
    const d = diffDecks(deck([]), deck([card('Unpriced', null), card('Cheap', 0.1)]));

    expect(names(d.added)).toEqual(['Cheap', 'Unpriced']);
    expect(d.added[1].priceEur).toBeNull();
  });

  it('reports the price and size deltas from the decks own totals', () => {
    const d = diffDecks(
      deck([card('Sol Ring', 1)], { totalPriceEur: 119.71, cardCount: 99 }),
      deck([card('Mana Crypt', 1)], { totalPriceEur: 522.44, cardCount: 99 }),
    );

    expect(d.priceDelta).toBe(402.73);
    expect(d.cardCountDelta).toBe(0);
  });

  it('reports a bracket delta only when both sides have one', () => {
    expect(diffDecks(deck([], { bracket: bracket(3) }), deck([], { bracket: bracket(4) })).bracketDelta).toBe(1);
    expect(diffDecks(deck([], { bracket: null }), deck([], { bracket: bracket(4) })).bracketDelta).toBeNull();
  });

  it('carries the image so a diff can be read as cards', () =>
    expect(diffDecks(deck([]), deck([{ ...card('Sol Ring'), imageUrl: 'https://img/sol.jpg' }])).added[0].imageUrl)
      .toBe('https://img/sol.jpg'));

  it('is antisymmetric: swapping the arguments swaps the sides', () => {
    const older = deck([card('Sol Ring')]);
    const newer = deck([card('Mana Crypt')]);

    expect(names(diffDecks(older, newer).added)).toEqual(names(diffDecks(newer, older).removed));
  });
});

describe('diffValue', () => {
  it('is zero for nothing', () => expect(diffValue([])).toBe(0));

  it('multiplies price by copies', () =>
    expect(diffValue([{ name: 'Island', copies: 3, priceEur: 0.5, typeLine: null, imageUrl: null, oracleId: null }]))
      .toBe(1.5));

  it('skips an unpriced card rather than counting it as zero-value', () =>
    // Same number either way; the point is that it does not throw and does not
    // silently claim the card is free.
    expect(diffValue([
      { name: 'Unpriced', copies: 1, priceEur: null, typeLine: null, imageUrl: null, oracleId: null },
      { name: 'Sol Ring', copies: 1, priceEur: 1.5, typeLine: null, imageUrl: null, oracleId: null },
    ])).toBe(1.5));
});
