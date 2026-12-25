import { ComponentFixture, TestBed } from '@angular/core/testing';
import { SavedDecksComponent } from './saved-decks.component';
import type { SavedDeckSummary } from '../api/api.types';

/**
 * The saved-deck list, grouped by commander.
 *
 * It owns which two versions are picked for comparison and reports the pair
 * rather than rendering it, because the comparison shows in the main pane.
 */
describe('SavedDecksComponent', () => {
  let fixture: ComponentFixture<SavedDecksComponent>;

  const deck = (id: string, over: Partial<SavedDeckSummary> = {}): SavedDeckSummary => ({
    id,
    name: `Choco — ${id}`,
    commanderSlug: 'choco-seeker-of-paradise',
    commanderName: 'Choco, Seeker of Paradise',
    totalPriceEur: 100,
    cardCount: 99,
    savedAt: '2026-12-25T11:00:00Z',
    bracketLevel: 4,
    bracketLabel: 'High-Power',
    budgetEur: 120,
    ...over,
  });

  const render = (decks: SavedDeckSummary[]) => {
    fixture.componentInstance.decks = decks;
    fixture.componentInstance.open.set(true);
    fixture.detectChanges();
  };

  const ev = () => ({ stopPropagation: () => {} }) as Event;

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [SavedDecksComponent] }).compileComponents();
    fixture = TestBed.createComponent(SavedDecksComponent);
  });

  it('starts collapsed, so the sidebar does not open on a list', () => {
    fixture.componentInstance.decks = [deck('a')];
    fixture.detectChanges();

    expect(fixture.componentInstance.open()).toBeFalse();
    expect(fixture.nativeElement.textContent).not.toContain('Choco — a');
  });

  it('reports a pair once two versions are picked', () => {
    const seen: ([string, string] | null)[] = [];
    render([deck('a'), deck('b')]);
    fixture.componentInstance.pairChanged.subscribe((p) => seen.push(p));

    fixture.componentInstance.toggleCompare(deck('a'), ev());
    fixture.componentInstance.toggleCompare(deck('b'), ev());

    expect(seen).toEqual([null, ['a', 'b']]);
  });

  it('drops the oldest pick when a third is chosen', () => {
    // The control never needs a reset, which is why it does not refuse.
    render([deck('a'), deck('b'), deck('c')]);

    fixture.componentInstance.toggleCompare(deck('a'), ev());
    fixture.componentInstance.toggleCompare(deck('b'), ev());
    fixture.componentInstance.toggleCompare(deck('c'), ev());

    expect(fixture.componentInstance.compareIds()).toEqual(['b', 'c']);
  });

  it('unpicks a version that was already picked', () => {
    render([deck('a'), deck('b')]);

    fixture.componentInstance.toggleCompare(deck('a'), ev());
    fixture.componentInstance.toggleCompare(deck('a'), ev());

    expect(fixture.componentInstance.compareIds()).toEqual([]);
  });

  it('starts over when the pick crosses to another commander', () => {
    // A diff of two unrelated lists is every card on both sides and says
    // nothing, so the second commander starts a fresh pair.
    const other = deck('t', { commanderSlug: 'teval-the-balanced-scale', commanderName: 'Teval' });
    render([deck('a'), other]);

    fixture.componentInstance.toggleCompare(deck('a'), ev());
    fixture.componentInstance.toggleCompare(other, ev());

    expect(fixture.componentInstance.compareIds()).toEqual(['t']);
  });

  it('clears the comparison when one of its decks is deleted', () => {
    const seen: ([string, string] | null)[] = [];
    render([deck('a'), deck('b')]);
    fixture.componentInstance.toggleCompare(deck('a'), ev());
    fixture.componentInstance.toggleCompare(deck('b'), ev());
    fixture.componentInstance.pairChanged.subscribe((p) => seen.push(p));

    fixture.componentInstance.remove('a', ev());

    expect(fixture.componentInstance.compareIds()).toEqual(['b']);
    expect(seen).toEqual([null]);
  });

  it('reports which deck to open', () => {
    const seen: string[] = [];
    render([deck('a')]);
    fixture.componentInstance.opened.subscribe((id) => seen.push(id));

    // The row itself is the control; the buttons inside it are vs and delete.
    (fixture.nativeElement.querySelector('li') as HTMLElement).click();

    expect(seen).toEqual(['a']);
  });

  it('offers no comparison for a commander with a single version', () => {
    // Nothing to compare it against, so the control would be a dead button.
    render([deck('only', { commanderSlug: 'solo', commanderName: 'Solo' })]);

    const vs = Array.from(fixture.nativeElement.querySelectorAll('button') as NodeListOf<HTMLElement>)
      .filter((b) => b.textContent?.trim() === 'vs');
    expect(vs.length).toBe(0);
  });
});
