import { commanderPresets, formatPresets } from './presets';
import { BRACKET_OPTIONS, THEME_OPTIONS } from './picker-options';

/**
 * The preset buttons carry their filters in their own definition, so a wrong
 * filter looks like a working button that quietly answers a different question.
 * Each case asserts the filters the label promises.
 */
describe('commanderPresets', () => {
  const run = (): { calls: unknown[]; fn: (f: unknown) => void } => {
    const calls: unknown[] = [];
    return { calls, fn: f => calls.push(f) };
  };

  const press = (key: string) => {
    const { calls, fn } = run();
    const preset = commanderPresets(fn).find(p => p.key === key);
    expect(preset).withContext(`preset '${key}' should exist`).toBeDefined();
    preset!.run();
    return calls[0] as Record<string, unknown>;
  };

  it('gives every preset a key, a label and a description', () => {
    // The description is what the button's title explains; an empty one is a
    // button nobody can tell apart from its neighbour.
    for (const p of commanderPresets(() => {})) {
      expect(p.key).toBeTruthy();
      expect(p.label).toBeTruthy();
      expect(p.description).toBeTruthy();
    }
  });

  it('uses distinct keys, since the key is what the template tracks by', () => {
    const keys = commanderPresets(() => {}).map(p => p.key);
    expect(new Set(keys).size).toBe(keys.length);
  });

  it('excludes basic lands from every staple query', () => {
    // A staples list topped by Island is a list nobody asked for.
    for (const p of commanderPresets(() => {})) {
      const { calls, fn } = run();
      commanderPresets(fn).find(x => x.key === p.key)!.run();
      expect((calls[0] as Record<string, unknown>)['excludeBasicLands'])
        .withContext(`${p.key} should exclude basic lands`).toBeTrue();
    }
  });

  it('caps the budget preset at the price its label promises', () => {
    expect(press('budget-under-5')['maxPriceEur']).toBe(5);
  });

  it('asks the tournament source for the top-4 preset, not the popularity one', () => {
    // The whole point of that button: EDHREC popularity and tournament
    // performance are different signals, and this one wants the second.
    const filters = press('top4-cedh');

    expect(filters['source']).toBe('Tournament');
    expect(filters['maxPlacement']).toBe(4);
    expect(filters['maxPriceEur']).toBe(5);
  });

  it('asks for synergy rather than inclusion on the archetype preset', () => {
    expect(press('high-synergy')['minSynergy']).toBeGreaterThan(0);
  });
});

describe('formatPresets', () => {
  it('gives every preset a key, a label and a description', () => {
    for (const p of formatPresets(() => {})) {
      expect(p.key).toBeTruthy();
      expect(p.label).toBeTruthy();
      expect(p.description).toBeTruthy();
    }
  });

  it('caps the top-8 preset at the placement and price its label promises', () => {
    const calls: unknown[] = [];
    formatPresets(f => calls.push(f)).find(p => p.key === 'format-top8-under-10')!.run();

    const filters = calls[0] as Record<string, unknown>;
    expect(filters['maxPlacement']).toBe(8);
    expect(filters['maxPriceEur']).toBe(10);
  });

  it('shares no key with the commander presets', () => {
    // Both lists feed the same template; a shared key would make two different
    // buttons look like one to the track-by.
    const commander = new Set(commanderPresets(() => {}).map(p => p.key));
    for (const p of formatPresets(() => {})) expect(commander.has(p.key)).toBeFalse();
  });
});

describe('picker options', () => {
  it('offers the five brackets plus "any"', () => {
    expect(BRACKET_OPTIONS.map(o => o.value)).toEqual([null, 1, 2, 3, 4, 5]);
  });

  it("names the brackets as WotC's 14 Dec 2026 revision does", () => {
    // These had drifted: the picker offered Core, Upgraded, Optimized and cEDH
    // while BracketRules.Labels on the API side already said Battlecruiser,
    // Clash, High-Power and Unlimited, so the dropdown and the response
    // disagreed about the same number. BracketLabelsMatchFrontendTests on the
    // API side pins the two arrays to each other; this pins the spelling.
    expect(BRACKET_OPTIONS.filter(o => o.value !== null).map(o => o.label)).toEqual([
      '1 — Exhibition',
      '2 — Battlecruiser',
      '3 — Clash',
      '4 — High-Power',
      '5 — Unlimited',
    ]);
  });

  it('offers the nine themes the builder accepts, each with a label', () => {
    expect(THEME_OPTIONS.length).toBe(9);
    for (const t of THEME_OPTIONS) {
      expect(t.key).toMatch(/^[a-z]+$/);
      expect(t.label).toBeTruthy();
    }
  });

  it('uses distinct theme keys', () => {
    const keys = THEME_OPTIONS.map(t => t.key);
    expect(new Set(keys).size).toBe(keys.length);
  });
});
