import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { DeckFitComponent } from './deck-fit.component';
import type { DeckFitPlan } from '../api/api.types';

/**
 * Placing owned cards into a saved deck.
 *
 * The component's own job is small — parse the box, call once, render two
 * orderings — so what is worth asserting is that it keeps the orderings apart
 * and shows the refusals, which are the half no ranking can give you.
 */
describe('DeckFitComponent', () => {
  let fixture: ComponentFixture<DeckFitComponent>;
  let http: HttpTestingController;

  const plan = (over: Partial<DeckFitPlan> = {}): DeckFitPlan => ({
    commanderName: 'The Ur-Sphinx',
    commanderSlug: 'the-ur-sphinx',
    fits: [],
    misfits: [],
    unlocks: [],
    addedPriceEur: 0,
    removedPriceEur: 0,
    bracketBefore: null,
    bracketAfter: null,
    protectedByPrimer: [],
    protectedAsComboPiece: [],
    notes: [],
    ...over,
  });

  const fit = (name: string, replaces: string, coverage: number, deckFit = 0) => ({
    card: { name, quantity: 1, isCommander: false, resolved: true, priceEur: 1, typeLine: 'Artifact', oracleText: null, manaValue: 1, role: 'Other', isGameChanger: false, isReserved: false },
    replaces: { name: replaces, quantity: 1, isCommander: false, resolved: true, priceEur: 1, typeLine: 'Artifact', oracleText: null, manaValue: 1, role: 'Other', isGameChanger: false, isReserved: false },
    coverage,
    deckFit,
    rationale: ['same role (Creature)'],
  }) as DeckFitPlan['fits'][number];

  const text = () => fixture.nativeElement.textContent as string;

  const check = (owned: string) => {
    fixture.componentInstance.owned.set(owned);
    fixture.detectChanges();
    fixture.componentInstance.run();
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [DeckFitComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    fixture = TestBed.createComponent(DeckFitComponent);
    http = TestBed.inject(HttpTestingController);
    fixture.componentRef.setInput('savedDeckId', 'deck-1');
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  it('reads one card per line and drops the blanks', () => {
    // A trailing newline is not a card, and neither is an indented blank.
    fixture.componentInstance.owned.set('Sol Ring\n\n  \nMana Crypt\n');
    expect(fixture.componentInstance.names()).toEqual(['Sol Ring', 'Mana Crypt']);
  });

  it('sends the saved deck id rather than a pasted list', () => {
    check('Sol Ring');

    const req = http.expectOne('http://localhost:5050/api/decks/fit');
    expect(req.request.body.savedDeckId).toBe('deck-1');
    expect(req.request.body.deckList).toBe('');
    expect(req.request.body.ownedCards).toEqual(['Sol Ring']);
    req.flush(plan());
  });

  it('does not call out with an empty box', () => {
    fixture.componentInstance.owned.set('   \n ');
    fixture.componentInstance.run();

    http.expectNone('http://localhost:5050/api/decks/fit');
  });

  it('shows where a card goes and what it costs the slot', () => {
    check('Bruvac the Grandiloquent');
    http.expectOne('http://localhost:5050/api/decks/fit')
      .flush(plan({ fits: [fit('Bruvac the Grandiloquent', 'Sphinx of False Conclusions', 3.73)] }));
    fixture.detectChanges();

    expect(text()).toContain('Bruvac the Grandiloquent');
    expect(text()).toContain('Sphinx of False Conclusions');
    expect(text()).toContain('3.73');
  });

  it('keeps coverage and unlocks as separate sections', () => {
    // They are two orderings of the same cards and they disagree. Rendering
    // one list would force a merge the engine deliberately does not make.
    check('Altar of Dementia');
    http.expectOne('http://localhost:5050/api/decks/fit').flush(plan({
      fits: [fit('Altar of Dementia', 'Cyclonic Rift', 1.74)],
      unlocks: [{
        cardName: 'Altar of Dementia',
        completes: [{ pieces: ['Kheru Goldkeeper', 'Gravecrawler', 'Altar of Dementia'], ownedPieces: ['Altar of Dementia'], produces: ['Infinite mill'], steps: ['Repeat.'], prerequisites: null }],
        oneCardAway: 48,
      }],
    }));
    fixture.detectChanges();

    expect(text()).toContain('Unlocks');
    expect(text()).toContain('Coverage');
    expect(text()).toContain('Kheru Goldkeeper + Gravecrawler + Altar of Dementia');
    expect(text()).toContain('48');
  });

  it('names every refusal with its reason', () => {
    // The useful half: "outside your colour identity" is an answer no ranking
    // can give, and it is what a pilot going through a box needs told.
    check('Wheel of Fortune');
    http.expectOne('http://localhost:5050/api/decks/fit').flush(plan({
      misfits: [{ name: 'Wheel of Fortune', verdict: 'OutOfColorIdentity', reason: 'Its colour identity includes R.' }],
    }));
    fixture.detectChanges();

    expect(text()).toContain('Wheel of Fortune');
    expect(text()).toContain('OutOfColorIdentity');
    expect(text()).toContain('Its colour identity includes R.');
  });

  it('surfaces a failed request instead of going quiet', () => {
    check('Sol Ring');
    http.expectOne('http://localhost:5050/api/decks/fit')
      .flush({ error: 'ownedCards is required and must not be empty.' }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();

    expect(text()).toContain('ownedCards is required');
    expect(fixture.componentInstance.loading()).toBeFalse();
  });

  it('stops showing as loading once the call settles', () => {
    check('Sol Ring');
    expect(fixture.componentInstance.loading()).toBeTrue();
    http.expectOne('http://localhost:5050/api/decks/fit').flush(plan());
    expect(fixture.componentInstance.loading()).toBeFalse();
  });
});
