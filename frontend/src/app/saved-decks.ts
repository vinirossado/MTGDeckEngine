import type { SavedDeckSummary } from './api/api.types';

/** One commander's saved decks, newest first. */
export interface CommanderDecks {
  slug: string;
  /** The printed name when the deck carries one, else the slug. */
  name: string;
  decks: SavedDeckSummary[];
}

/**
 * Saved decks grouped by the commander they were built for.
 *
 * The reason to save a second deck for one commander is almost always a
 * different budget, so the versions belong together — a flat list interleaves
 * them with every other commander's and leaves comparing to the reader.
 *
 * Commanders are ordered by their most recent save, not alphabetically: the one
 * being worked on is the one you want at the top. Within a commander the input
 * order is kept, which the API already returns newest-first.
 */
/**
 * A commander's name as a heading: its front face.
 *
 * A double-faced commander is stored under Scryfall's full name, and for Neriv
 * both halves are called the same thing — so the header read "Neriv, Heart of
 * the Storm // Neriv, Heart of the Storm". The front face is the half the card
 * is named and slugged for everywhere else.
 */
export function commanderHeading(name: string): string {
  return name.split(' // ')[0].trim();
}

export function groupByCommander(decks: readonly SavedDeckSummary[]): CommanderDecks[] {
  const bins = new Map<string, CommanderDecks>();

  for (const d of decks) {
    const slug = d.commanderSlug;
    const existing = bins.get(slug);
    if (existing) {
      existing.decks.push(d);
      // A name beats a slug whichever row carries it: older decks were saved
      // before the display name was stored, and one group should not be headed
      // by a slug because the oldest version in it predates the field.
      if (!existing.name.includes(' ') && d.commanderName)
        existing.name = commanderHeading(d.commanderName);
    } else {
      bins.set(slug, {
        slug,
        name: d.commanderName ? commanderHeading(d.commanderName) : slug,
        decks: [d],
      });
    }
  }

  return [...bins.values()];
}

/**
 * What differs between two saved versions, as a short line.
 *
 * Only the fields a build decides: budget, what it actually spent, the card
 * count and the bracket. Comparing names would compare the label, not the deck.
 */
export function versionLabel(d: SavedDeckSummary): string {
  const parts: string[] = [];
  if (d.budgetEur != null) parts.push(`€${Math.round(d.budgetEur)} budget`);
  parts.push(`€${d.totalPriceEur.toFixed(2)} spent`);
  parts.push(`${d.cardCount} cards`);
  if (d.bracketLevel != null) parts.push(`B${d.bracketLevel}`);
  return parts.join(' · ');
}
