import type { BudgetDeck, CardRecommendation, CommanderSummary } from './api/api.types';

/**
 * A decklist as the import boxes want it: "N Card Name", one per line, sorted.
 *
 * Pure, and out of the component for that reason — it takes cards and a name
 * and returns text, with no signal, service or DOM anywhere in it.
 *
 * The blank line before the commander is load-bearing: it is what tells an
 * importer the card belongs in the command zone rather than the 99.
 */
export function buildDecklistText(
  cards: readonly CardRecommendation[],
  commanderName: string | null,
): string {
  const counts = new Map<string, number>();
  for (const card of cards) {
    const name = (card.name ?? '').trim();
    if (!name) continue;
    counts.set(name, (counts.get(name) ?? 0) + 1);
  }

  const lines = [...counts.entries()]
    .sort(([a], [b]) => a.localeCompare(b, 'en'))
    .map(([name, n]) => `${n} ${name}`);

  return commanderName
    ? `${lines.join('\n')}\n\n1 ${commanderName}\n`
    : `${lines.join('\n')}\n`;
}

/** Lines that carry a card, which is what "99 cards" should count. */
export function countDecklistLines(text: string): number {
  return text.split('\n').filter(l => l.trim().length > 0).length;
}

/**
 * Printed name of a deck's commander.
 *
 * Prefers what the API returned over the commander dropdown: that list is
 * capped at 500 and sorted by play count, so a low-play commander is simply
 * absent from it and the export would silently lose its command-zone block.
 */
export function resolveCommanderName(
  deck: BudgetDeck | null,
  fallbackSlug: string,
  commanders: readonly CommanderSummary[],
): string | null {
  if (deck?.commanderName) return deck.commanderName;
  const slug = deck?.commanderSlug ?? fallbackSlug;
  return commanders.find(c => c.commanderSlug === slug)?.name ?? null;
}
