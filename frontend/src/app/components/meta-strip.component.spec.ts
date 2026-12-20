import { ComponentFixture, TestBed } from '@angular/core/testing';
import { CommanderMetaStripComponent, FormatMetaStripComponent } from './meta-strip.component';
import type { CommanderMeta, FormatMeta } from '../api/api.types';

/**
 * The strips render numbers, and the badge says what the numbers are.
 *
 * The badge is the part worth testing: where a figure comes from changes what it
 * means. The aggregate covers all of EDHTop16's dataset, derived figures only
 * the tournaments this graph ingested — and the second is a floor, not a meta
 * share. Losing that distinction turns a partial count into a claim.
 */
describe('CommanderMetaStripComponent', () => {
  let fixture: ComponentFixture<CommanderMetaStripComponent>;

  const meta = (over: Partial<CommanderMeta> = {}): CommanderMeta => ({
    commanderSlug: 'xyris-the-writhing-storm',
    tournamentEntryCount: 67,
    topCutCount: 9,
    winRate: 0.432,
    conversionRate: null,
    metaShare: 0.0123,
    top4DeckCount: 4,
    top16DeckCount: 9,
    latestTopCutDate: null,
    source: 'DerivedFromEntries',
    ...over,
  });

  const render = (m: CommanderMeta): string => {
    fixture.componentRef.setInput('meta', m);
    fixture.detectChanges();
    return (fixture.nativeElement as HTMLElement).textContent ?? '';
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [CommanderMetaStripComponent] })
      .compileComponents();
    fixture = TestBed.createComponent(CommanderMetaStripComponent);
  });

  it('shows the entry and top-cut counts it was given', () => {
    const text = render(meta());

    expect(text).toContain('67');
    expect(text).toContain('9');
  });

  it('formats a win rate as a percentage', () => {
    expect(render(meta({ winRate: 0.432 }))).toContain('43.2%');
  });

  it('shows a dash rather than 0% when there is no win rate', () => {
    // 0% and "we have no idea" are different facts about a commander, and a
    // zero would be read as the first.
    const text = render(meta({ winRate: null, metaShare: null }));

    expect(text).toContain('—');
    expect(text).not.toContain('0.0%');
  });

  it('names EDHTop16 as the source when the figures are its aggregate', () => {
    expect(render(meta({ source: 'EdhTop16Aggregate' }))).toContain('EDHTop16');
  });

  it('says the figures came from ingested decks when they were derived', () => {
    // The badge that keeps a floor from reading as the whole meta.
    expect(render(meta({ source: 'DerivedFromEntries' }))).toContain('from ingested decks');
  });

  it('says there is no data rather than showing a source that did not supply it', () => {
    expect(render(meta({ source: 'None' }))).toContain('no data');
  });
});

describe('FormatMetaStripComponent', () => {
  it('shows the counts for a whole format', async () => {
    await TestBed.configureTestingModule({ imports: [FormatMetaStripComponent] })
      .compileComponents();
    const fixture = TestBed.createComponent(FormatMetaStripComponent);

    fixture.componentRef.setInput('meta', {
      format: 'EDH',
      tournamentCount: 2221,
      deckCount: 56182,
      entryCount: 56307,
      top4DeckCount: 1200,
      top16DeckCount: 4800,
      latestTournamentDate: null,
    } as FormatMeta);
    fixture.detectChanges();

    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('EDH');
    expect(text).toContain('2221');
    expect(text).toContain('56182');
  });
});
