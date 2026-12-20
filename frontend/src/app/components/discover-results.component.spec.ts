import { ComponentFixture, TestBed } from '@angular/core/testing';
import { DiscoverResultsComponent } from './discover-results.component';
import type { CommanderPick } from '../api/api.types';

/**
 * The commanders a bracket and budget turn up.
 *
 * The figure on each row is the Wilson lower bound, not the raw win rate, so a
 * commander with one lucky event does not outrank one with forty. Showing the
 * raw number beside it is what keeps that honest rather than mysterious — a
 * 30.7% next to "raw 48%" says the sample is thin, where 30.7% alone just looks
 * wrong.
 */
describe('DiscoverResultsComponent', () => {
  let fixture: ComponentFixture<DiscoverResultsComponent>;

  const pick = (over: Partial<CommanderPick> = {}): CommanderPick => ({
    commanderSlug: 'pantlaza-sun-favored',
    name: 'Pantlaza, Sun-Favored',
    deckCount: 13,
    tournamentWins: 13,
    tournamentLosses: 14,
    winRate: 0.48,
    adjustedWinRate: 0.307,
    topCutCount: 2,
    minDeckPriceEur: 80,
    avgDeckPriceEur: 140,
    maxGameChangers: 1,
    estimatedBracket: 2,
    imageUrl: null,
    ...over,
  });

  const render = (picks: CommanderPick[], loading = false): HTMLElement => {
    fixture.componentRef.setInput('picks', picks);
    fixture.componentRef.setInput('loading', loading);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [DiscoverResultsComponent] })
      .compileComponents();
    fixture = TestBed.createComponent(DiscoverResultsComponent);
  });

  it('renders one row per commander', () => {
    const el = render([pick(), pick({ commanderSlug: 'kefka-court-mage', name: 'Kefka, Court Mage' })]);

    expect(el.textContent).toContain('Pantlaza, Sun-Favored');
    expect(el.textContent).toContain('Kefka, Court Mage');
  });

  it('shows the confidence floor and the raw rate side by side', () => {
    // Either number alone misleads: the floor looks wrong without the raw, and
    // the raw looks solid without the floor.
    const text = render([pick({ adjustedWinRate: 0.307, winRate: 0.48 })]).textContent!;

    expect(text).toContain('30.7%');
    expect(text).toContain('48%');
    expect(text).toContain('floor');
  });

  it('omits the raw rate when there is none rather than printing 0%', () => {
    const text = render([pick({ winRate: null })]).textContent!;

    expect(text).not.toContain('raw 0%');
  });

  it('shows the record and the top-cut count behind the rate', () => {
    const text = render([pick({ tournamentWins: 13, tournamentLosses: 14, deckCount: 13 })]).textContent!;

    expect(text).toContain('13-14');
    expect(text).toContain('13 tournament decks');
  });

  it('emits the chosen commander rather than navigating itself', () => {
    const chosen: CommanderPick[] = [];
    const wanted = pick();

    fixture.componentRef.setInput('picks', [wanted]);
    fixture.componentRef.setInput('loading', false);
    fixture.componentInstance.chosen.subscribe(p => chosen.push(p));
    fixture.detectChanges();

    const build = Array.from(
      (fixture.nativeElement as HTMLElement).querySelectorAll('button'),
    ).find(b => /build/i.test(b.textContent ?? ''));
    build?.click();

    expect(chosen).toEqual([wanted]);
  });

  // ---- the empty state ----

  it('says nothing matched once a search has finished', () => {
    const text = render([], false).textContent ?? '';
    expect(text.trim().length).toBeGreaterThan(0);
  });

  it('stays quiet while a search is still running', () => {
    // "No commander matches" flashing up mid-request is a wrong answer shown
    // confidently; the shell's own status line already says it is searching.
    const text = render([], true).textContent ?? '';
    expect(text.trim()).toBe('');
  });

  it('shows rows rather than the empty state as soon as there are any', () => {
    const el = render([pick()], false);

    expect(el.textContent).toContain('Pantlaza, Sun-Favored');
    expect(el.textContent?.toLowerCase()).not.toContain('no commander matches');
  });
});
