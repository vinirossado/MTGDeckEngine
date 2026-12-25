import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { DeckCompareComponent } from './deck-compare.component';
import type { CardRecommendation, SavedDeck } from '../api/api.types';

/**
 * Two saved versions of one deck, side by side.
 *
 * What is worth asserting here is not the arithmetic — `deck-diff` owns that —
 * but the two things only the component decides: that both versions are fetched
 * as one unit, and that the older one is the "before" however the pair was
 * picked.
 */
describe('DeckCompareComponent', () => {
  let fixture: ComponentFixture<DeckCompareComponent>;
  let http: HttpTestingController;

  const card = (name: string, priceEur: number | null = 1): CardRecommendation => ({
    oracleId: `oid-${name}`, name, category: null, inclusionPct: null, synergyScore: null,
    priceEur, topCutAppearances: null, imageUrl: null, typeLine: 'Artifact',
  });

  const deck = (id: string, savedAt: string, cards: CardRecommendation[], total: number): SavedDeck => ({
    id, name: `v-${id}`, commanderSlug: 'choco-seeker-of-paradise',
    totalPriceEur: total, cardCount: cards.length, savedAt, cards,
    bracket: null, notes: null, budgetEur: null, commanderName: 'Choco, Seeker of Paradise',
  });

  const url = (id: string) => `http://localhost:5050/api/decks/${id}`;
  const text = () => fixture.nativeElement.textContent as string;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [DeckCompareComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    fixture = TestBed.createComponent(DeckCompareComponent);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  const compare = (a: string, b: string) => {
    fixture.componentRef.setInput('ids', [a, b]);
    fixture.detectChanges();
  };

  it('fetches both versions', () => {
    compare('old', 'new');

    http.expectOne(url('old')).flush(deck('old', '2026-12-01T00:00:00Z', [card('Sol Ring')], 1));
    http.expectOne(url('new')).flush(deck('new', '2026-12-25T00:00:00Z', [card('Mana Crypt', 40)], 40));
    fixture.detectChanges();

    expect(text()).toContain('Mana Crypt');
    expect(text()).toContain('Sol Ring');
  });

  it('reads the older save as the before, whichever order it was given', () => {
    // The pair comes from two clicks and carries no order of its own, so the
    // clock decides — otherwise a diff reads backwards half the time.
    compare('new', 'old');

    http.expectOne(url('new')).flush(deck('new', '2026-12-25T00:00:00Z', [card('Mana Crypt', 40)], 40));
    http.expectOne(url('old')).flush(deck('old', '2026-12-01T00:00:00Z', [card('Sol Ring')], 1));
    fixture.detectChanges();

    expect(fixture.componentInstance.older()?.id).toBe('old');
    expect(fixture.componentInstance.newer()?.id).toBe('new');
    expect(fixture.componentInstance.diff()?.priceDelta).toBe(39);
  });

  it('does not call out for a deck compared with itself', () => {
    compare('same', 'same');

    http.expectNone(url('same'));
  });

  it('says so when two versions hold the same cards', () => {
    compare('a', 'b');

    http.expectOne(url('a')).flush(deck('a', '2026-12-01T00:00:00Z', [card('Sol Ring')], 1));
    http.expectOne(url('b')).flush(deck('b', '2026-12-25T00:00:00Z', [card('Sol Ring')], 1));
    fixture.detectChanges();

    expect(text()).toContain('exactly the same cards');
  });

  it('surfaces a failed load instead of rendering half a comparison', () => {
    compare('a', 'b');

    http.expectOne(url('a')).flush(deck('a', '2026-12-01T00:00:00Z', [card('Sol Ring')], 1));
    http.expectOne(url('b')).flush('nope', { status: 404, statusText: 'Not Found' });
    fixture.detectChanges();

    expect(fixture.componentInstance.diff()).toBeNull();
    expect(fixture.componentInstance.error()).toBeTruthy();
    expect(fixture.componentInstance.loading()).toBeFalse();
  });

  it('counts copies, not rows, in the section headings', () => {
    compare('a', 'b');

    http.expectOne(url('a')).flush(deck('a', '2026-12-01T00:00:00Z', [], 0));
    http.expectOne(url('b')).flush(
      deck('b', '2026-12-25T00:00:00Z', [card('Island', 0.5), card('Island', 0.5), card('Sol Ring')], 2),
    );
    fixture.detectChanges();

    // Two Islands and a Sol Ring is three cards in, on two rows.
    expect(fixture.componentInstance.copies(fixture.componentInstance.diff()!.added)).toBe(3);
  });
});
