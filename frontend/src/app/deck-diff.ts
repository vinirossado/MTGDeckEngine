import type { CardRecommendation, SavedDeck } from './api/api.types';

/** A card that differs, with how many copies and what they cost. */
export interface DiffEntry {
  name: string;
  /** Copies added or removed — never zero, and always positive. */
  copies: number;
  /** Price of one copy, null when the card has none. */
  priceEur: number | null;
  typeLine: string | null;
  imageUrl: string | null;
  oracleId: string | null;
}

export interface DeckDiff {
  /** In the newer deck and not the older, or in greater number. */
  added: DiffEntry[];
  /** In the older and not the newer, or in smaller number. */
  removed: DiffEntry[];
  /** Copies present in both, counted as copies rather than as names. */
  sharedCopies: number;
  /** Newer total minus older total. */
  priceDelta: number;
  cardCountDelta: number;
  bracketDelta: number | null;
}

/**
 * What changed between two saved versions of a deck.
 *
 * Counted as a multiset, not a set of names, because a decklist legitimately
 * repeats one: ten Islands against twelve is two Islands added, and treating
 * the name as present-or-absent would report no change at all.
 *
 * Entries are ordered by what they cost — the expensive swaps are the decision
 * the budget made, and the cheap ones are mostly basics shuffling.
 */
export function diffDecks(older: SavedDeck, newer: SavedDeck): DeckDiff {
  const a = countByName(older.cards);
  const b = countByName(newer.cards);
  const facts = new Map<string, CardRecommendation>();
  for (const c of [...older.cards, ...newer.cards]) if (!facts.has(c.name)) facts.set(c.name, c);

  const added: DiffEntry[] = [];
  const removed: DiffEntry[] = [];
  let sharedCopies = 0;

  for (const name of new Set([...a.keys(), ...b.keys()])) {
    const before = a.get(name) ?? 0;
    const after = b.get(name) ?? 0;
    sharedCopies += Math.min(before, after);

    const delta = after - before;
    if (delta === 0) continue;
    (delta > 0 ? added : removed).push(entry(facts.get(name)!, Math.abs(delta)));
  }

  return {
    added: byCost(added),
    removed: byCost(removed),
    sharedCopies,
    priceDelta: round(newer.totalPriceEur - older.totalPriceEur),
    cardCountDelta: newer.cardCount - older.cardCount,
    bracketDelta:
      newer.bracket && older.bracket ? newer.bracket.level - older.bracket.level : null,
  };
}

/** Total price of the copies in a list of entries. */
export function diffValue(entries: readonly DiffEntry[]): number {
  return round(entries.reduce((sum, e) => sum + (e.priceEur ?? 0) * e.copies, 0));
}

function countByName(cards: readonly CardRecommendation[]): Map<string, number> {
  const counts = new Map<string, number>();
  for (const c of cards) counts.set(c.name, (counts.get(c.name) ?? 0) + 1);
  return counts;
}

function entry(c: CardRecommendation, copies: number): DiffEntry {
  return {
    name: c.name,
    copies,
    priceEur: c.priceEur ?? null,
    typeLine: c.typeLine ?? null,
    imageUrl: c.imageUrl ?? null,
    oracleId: c.oracleId ?? null,
  };
}

/** Dearest first, then by name so two runs agree about equal rows. */
function byCost(entries: DiffEntry[]): DiffEntry[] {
  return entries.sort(
    (x, y) =>
      (y.priceEur ?? 0) * y.copies - (x.priceEur ?? 0) * x.copies ||
      x.name.localeCompare(y.name),
  );
}

function round(v: number): number {
  return Math.round(v * 100) / 100;
}
