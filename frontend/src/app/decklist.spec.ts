import { buildDecklistText, countDecklistLines, resolveCommanderName } from './decklist';
import type { BudgetDeck, CardRecommendation, CommanderSummary } from './api/api.types';

/**
 * The export, which is the one piece of the frontend whose output someone
 * pastes somewhere else.
 *
 * A wrong number or a missing blank line here does not look broken — it looks
 * like a decklist, right up until Moxfield puts the commander in the 99.
 */
describe('buildDecklistText', () => {
  const card = (name: string): CardRecommendation =>
    ({ oracleId: name, name } as CardRecommendation);

  it('writes one line per distinct card, with its count', () => {
    const text = buildDecklistText([card('Island'), card('Island'), card('Sol Ring')], null);

    expect(text).toContain('2 Island');
    expect(text).toContain('1 Sol Ring');
  });

  it('sorts by name so two exports of the same deck are identical', () => {
    // Without it the list follows whatever order the API returned and a diff
    // between two builds is unreadable.
    const text = buildDecklistText([card('Zurgo'), card('Arcane Signet'), card('Mox Opal')], null);

    expect(text.trim().split('\n')).toEqual(['1 Arcane Signet', '1 Mox Opal', '1 Zurgo']);
  });

  it('puts a blank line before the commander', () => {
    // Load-bearing: the blank line is what tells an importer the card belongs
    // in the command zone rather than the 99.
    const text = buildDecklistText([card('Sol Ring')], 'Xyris, the Writhing Storm');

    expect(text).toBe('1 Sol Ring\n\n1 Xyris, the Writhing Storm\n');
  });

  it('omits the commander block when there is no commander', () => {
    expect(buildDecklistText([card('Sol Ring')], null)).toBe('1 Sol Ring\n');
  });

  it('skips cards with no usable name rather than writing "1 "', () => {
    // The API has returned blanks for unresolved cards; a bare count would be
    // rejected by every importer and blamed on the importer.
    const text = buildDecklistText(
      [card('Sol Ring'), card('   '), { oracleId: 'x' } as CardRecommendation],
      null,
    );

    expect(text.trim().split('\n')).toEqual(['1 Sol Ring']);
  });

  it('trims surrounding whitespace off a name before counting it', () => {
    // Otherwise " Sol Ring" and "Sol Ring" are two entries of one each.
    const text = buildDecklistText([card(' Sol Ring'), card('Sol Ring ')], null);

    expect(text.trim()).toBe('2 Sol Ring');
  });

  it('produces no card lines for an empty deck', () => {
    expect(buildDecklistText([], null).trim()).toBe('');
  });
});

describe('countDecklistLines', () => {
  it('counts the lines that carry a card', () => {
    expect(countDecklistLines('1 Sol Ring\n1 Island\n')).toBe(2);
  });

  it('does not count the blank line before the commander', () => {
    // A 99-card deck plus its commander is 100 lines, not 101.
    expect(countDecklistLines('1 Sol Ring\n\n1 Xyris, the Writhing Storm\n')).toBe(2);
  });

  it('counts nothing in an empty export', () => {
    expect(countDecklistLines('')).toBe(0);
    expect(countDecklistLines('\n\n')).toBe(0);
  });
});

describe('resolveCommanderName', () => {
  const commanders = [
    { commanderSlug: 'xyris-the-writhing-storm', name: 'Xyris, the Writhing Storm' },
    { commanderSlug: 'kefka-court-mage', name: 'Kefka, Court Mage' },
  ] as CommanderSummary[];

  const deck = (over: Partial<BudgetDeck>): BudgetDeck => over as BudgetDeck;

  it('prefers the name the API returned', () => {
    // The dropdown is capped at 500 and sorted by play count, so a low-play
    // commander is simply absent from it — trusting the list first would lose
    // the command-zone block for exactly the commanders nobody plays.
    const name = resolveCommanderName(
      deck({ commanderName: 'Omarthis, Ghostfire Initiate', commanderSlug: 'omarthis' }),
      'xyris-the-writhing-storm',
      commanders,
    );

    expect(name).toBe('Omarthis, Ghostfire Initiate');
  });

  it("falls back to the dropdown using the deck's slug", () => {
    expect(resolveCommanderName(deck({ commanderSlug: 'kefka-court-mage' }), 'xyris', commanders))
      .toBe('Kefka, Court Mage');
  });

  it('falls back to the selected slug when there is no deck yet', () => {
    expect(resolveCommanderName(null, 'xyris-the-writhing-storm', commanders))
      .toBe('Xyris, the Writhing Storm');
  });

  it('returns null rather than a slug when nothing knows the name', () => {
    // A slug in the command zone would be a card no importer can resolve, which
    // is worse than no commander line at all.
    expect(resolveCommanderName(null, 'never-ingested-commander', commanders)).toBeNull();
  });
});
