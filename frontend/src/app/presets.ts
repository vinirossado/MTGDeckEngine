import type { MtgApiService } from './api/mtg-api.service';

/** One button in the preset row: a label, why you would press it, and what it runs. */
export interface Preset {
  key: string;
  label: string;
  description: string;
  run: () => void;
}

type RecsFilters = Parameters<MtgApiService['recommendations']>[1];
type StapleOptions = {
  maxPriceEur?: number;
  maxPlacement?: number;
  minDeckCount?: number;
  limit?: number;
};

/**
 * The preset queries, as data.
 *
 * They are factories rather than a constant because each one closes over the
 * component's runner — the preset decides *which* filters, the component owns
 * *how* a query is issued. Keeping the filters and the wording out here is the
 * point: a list of named queries is the kind of thing that grows, and it was
 * sixty lines in the middle of a component that does nine other things.
 */
export function commanderPresets(run: (filters: RecsFilters) => void): Preset[] {
  return [
    {
      key: 'top-staples',
      label: 'Top 25 staples (no basics)',
      description: 'Highest-inclusion cards, basic lands excluded.',
      run: () => run({ excludeBasicLands: true, limit: 25 }),
    },
    {
      key: 'budget-under-5',
      label: 'Best under €5',
      description: 'Top-inclusion cards capped at €5 each.',
      run: () => run({ maxPriceEur: 5, excludeBasicLands: true, limit: 25 }),
    },
    {
      key: 'top4-cedh',
      label: 'Top 4 tournament cards under €5',
      description: 'Cards from Top-4 finishing decks (tournament source).',
      run: () =>
        run({
          source: 'Tournament',
          maxPlacement: 4,
          maxPriceEur: 5,
          excludeBasicLands: true,
          limit: 25,
        }),
    },
    {
      key: 'high-synergy',
      label: 'High-synergy archetype glue',
      description: "Cards more common in *this* commander's decks than the meta.",
      run: () => run({ minSynergy: 0.4, excludeBasicLands: true, limit: 25 }),
    },
  ];
}

export function formatPresets(run: (opts: StapleOptions) => void): Preset[] {
  return [
    {
      key: 'format-staples',
      label: 'Top 25 format staples',
      description: 'Most-played cards in this format (any placement).',
      run: () => run({ minDeckCount: 1, limit: 25 }),
    },
    {
      key: 'format-top8-under-10',
      label: 'Top 8 cards under €10',
      description: 'Cards in Top-8 finishing decks, capped at €10 each.',
      run: () => run({ maxPlacement: 8, maxPriceEur: 10, minDeckCount: 1, limit: 25 }),
    },
    {
      key: 'format-budget-under-5',
      label: 'Budget gems under €5',
      description: 'Cheap cards that still appear in winning lists.',
      run: () => run({ maxPriceEur: 5, minDeckCount: 2, limit: 30 }),
    },
  ];
}
