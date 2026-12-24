/**
 * Where a card's picture comes from, and what to show when there isn't one.
 *
 * The URL is stored on the card node in the graph (`mtg:hasImageUrl`, written
 * by the Scryfall ingest) and travels in every card payload, so nothing here
 * fetches anything — it only decides what to put in `src`.
 */

/** A labelled card-shaped placeholder, as a data URI. */
export function cardPlaceholder(label: string): string {
  return (
    'data:image/svg+xml;utf8,' +
    encodeURIComponent(
      '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 488 680">' +
        '<rect width="100%" height="100%" fill="#18253c"/>' +
        '<text x="50%" y="50%" font-family="sans-serif" font-size="36" fill="#93a3bd"' +
        ` text-anchor="middle" dy=".3em">${label}</text></svg>`,
    )
  );
}

/**
 * Basic lands the builder synthesises carry an id of its own making
 * (`basic-<name>-<n>`) and are not Scryfall cards, so a lookup for one is a
 * request that cannot succeed. They get a named placeholder instead.
 */
export function isSynthesisedId(oracleId: string | null | undefined): boolean {
  return !!oracleId?.startsWith('basic-');
}

/**
 * Scryfall's own picture for an oracle id, resolved by the server.
 *
 * The last resort, for a card whose stored URL is missing. It is a search
 * request, which Scryfall rate-limits harder than the rest of its API, so it
 * must never be what a full grid uses — lazy loading is what bounds the burst
 * to the few cards actually on screen.
 */
export function scryfallImageUrl(oracleId: string): string {
  const q = encodeURIComponent(`oracleid:${oracleId}`);
  return `https://api.scryfall.com/cards/search?q=${q}&format=image&version=normal&unique=cards`;
}

/**
 * The `src` for a card: its stored URL, then Scryfall by oracle id, then a
 * placeholder bearing its name.
 */
export function cardImageSrc(
  card: { name: string; oracleId?: string | null; imageUrl?: string | null },
): string {
  if (isSynthesisedId(card.oracleId)) return cardPlaceholder(card.name);
  if (card.imageUrl) return card.imageUrl;
  return card.oracleId ? scryfallImageUrl(card.oracleId) : cardPlaceholder(card.name);
}

/** Swap a broken image for the placeholder, so a dead URL leaves no gap. */
export function onCardImageError(ev: Event, label = 'no image'): void {
  const img = ev.target as HTMLImageElement;
  const fallback = cardPlaceholder(label);
  // Guard against a loop: if the placeholder itself fails, stop.
  if (img.src !== fallback) img.src = fallback;
}
