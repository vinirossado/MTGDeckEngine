/**
 * Grouping a decklist by card type, the way a deckbuilder prints it.
 *
 * Separate from `CardRole`, which is functional (Ramp, Draw, Removal) and
 * answers what a card *does*. This answers what it *is*, which is the grouping
 * you check a list against: 37 lands, 19 creatures, and so on.
 */

/** In the order a decklist is read, not alphabetical. */
export const CARD_TYPES = [
  'Commander',
  'Creature',
  'Instant',
  'Sorcery',
  'Artifact',
  'Enchantment',
  'Planeswalker',
  'Battle',
  'Land',
  'Other',
] as const;

export type CardType = (typeof CARD_TYPES)[number];

/**
 * The one group a card belongs in.
 *
 * Order of the checks is the whole content of this function, because types
 * combine. Land wins over everything: Dryad Arbor is a land drop first, and the
 * land count is the number a pilot actually checks. Creature wins over
 * Artifact and Enchantment, so an Artifact Creature and a Saga Creature both
 * read as creatures rather than as permanents nobody attacks with.
 *
 * A double-faced card is grouped by its front face, which is the half you cast.
 */
export function cardTypeOf(
  card: { typeLine?: string | null; isCommander?: boolean },
): CardType {
  if (card.isCommander) return 'Commander';

  const front = (card.typeLine ?? '').split(' // ')[0];
  if (!front) return 'Other';

  const has = (t: string) => new RegExp(`\\b${t}\\b`, 'i').test(front);

  if (has('Land')) return 'Land';
  if (has('Creature')) return 'Creature';
  if (has('Instant')) return 'Instant';
  if (has('Sorcery')) return 'Sorcery';
  if (has('Artifact')) return 'Artifact';
  if (has('Enchantment')) return 'Enchantment';
  if (has('Planeswalker')) return 'Planeswalker';
  if (has('Battle')) return 'Battle';
  return 'Other';
}

export interface CardTypeGroup<T> {
  type: CardType;
  cards: T[];
}

/**
 * The cards split into groups, in reading order, with empty groups dropped.
 *
 * Within a group the input order is kept: the caller has already sorted, and
 * re-sorting here would silently override a filter's own ranking.
 */
export function groupByType<T extends { typeLine?: string | null; isCommander?: boolean }>(
  cards: readonly T[],
): CardTypeGroup<T>[] {
  const bins = new Map<CardType, T[]>();
  for (const c of cards) {
    const t = cardTypeOf(c);
    (bins.get(t) ?? bins.set(t, []).get(t)!).push(c);
  }
  return CARD_TYPES.filter((t) => bins.has(t)).map((type) => ({ type, cards: bins.get(type)! }));
}
