/**
 * The fixed option lists the pickers render.
 *
 * Data, not behaviour — out of the component because a list that grows every
 * time a feature lands does not belong in the middle of one that does nine
 * other things.
 */

/** Deck themes the builder accepts, mirroring `DeckTheme` on the API side. */
export const THEME_OPTIONS: ReadonlyArray<{ key: string; label: string }> = [
  { key: 'wheel',     label: 'Wheels' },
  { key: 'lifedrain', label: 'Life drain' },
  { key: 'tokens',    label: 'Tokens' },
  { key: 'storm',     label: 'Storm' },
  { key: 'stax',      label: 'Stax' },
  { key: 'blink',     label: 'Blink' },
  { key: 'sacrifice', label: 'Sacrifice' },
  { key: 'counters',  label: '+1/+1 counters' },
  { key: 'graveyard', label: 'Graveyard' },
];

/**
 * Commander Brackets, with WotC's names as revised 14 December 2026.
 *
 * These had drifted: the picker still offered "Core", "Upgraded", "Optimized"
 * and "cEDH" while `BracketRules.Labels` on the API side had been renamed to
 * Battlecruiser, Clash, High-Power and Unlimited — so the dropdown and the
 * response disagreed about the same number. Kept in step with that array by
 * hand; it is the authority.
 */
export const BRACKET_OPTIONS: ReadonlyArray<{ value: number | null; label: string }> = [
  { value: null, label: 'Any bracket' },
  { value: 1, label: '1 — Exhibition' },
  { value: 2, label: '2 — Battlecruiser' },
  { value: 3, label: '3 — Clash' },
  { value: 4, label: '4 — High-Power' },
  { value: 5, label: '5 — Unlimited' },
];
