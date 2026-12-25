import { ComponentFixture, TestBed } from '@angular/core/testing';
import { PrimerCardsComponent } from './primer-cards.component';
import type { PrimerCard } from '../api/api.types';

/**
 * The Primer tab's card pane.
 *
 * It owns the filter, the combo-only toggle and the choice between reading the
 * deck as text or as pictures. It deliberately does not own the selection rule:
 * it is handed the names to keep lit, so a card's relationship to a combo is
 * decided in one place and not two.
 */
describe('PrimerCardsComponent', () => {
  let fixture: ComponentFixture<PrimerCardsComponent>;

  const card = (over: Partial<PrimerCard> = {}): PrimerCard => ({
    name: 'Sol Ring',
    oracleId: 'oid-sol',
    quantity: 1,
    isCommander: false,
    priceEur: 1.5,
    manaValue: 1,
    typeLine: 'Artifact',
    oracleText: null,
    imageUrl: 'https://cards.scryfall.io/normal/front/a/b/sol.jpg',
    role: 'Ramp',
    isGameChanger: false,
    gameChangerCategory: null,
    isReserved: false,
    comboIds: [],
    ...over,
  }) as PrimerCard;

  const render = (cards: PrimerCard[], over: Partial<PrimerCardsComponent> = {}) => {
    fixture.componentInstance.cards = cards;
    Object.assign(fixture.componentInstance, over);
    fixture.detectChanges();
  };

  const imgs = () => Array.from(
    fixture.nativeElement.querySelectorAll('img') as NodeListOf<HTMLImageElement>);
  const rows = () => Array.from(fixture.nativeElement.querySelectorAll('li') as NodeListOf<HTMLElement>);

  beforeEach(async () => {
    await TestBed.configureTestingModule({ imports: [PrimerCardsComponent] }).compileComponents();
    fixture = TestBed.createComponent(PrimerCardsComponent);
  });

  it('opens on the list, which costs no images', () => {
    render([card()]);

    expect(fixture.componentInstance.layout).toBe('list');
    expect(rows().length).toBe(1);
    expect(imgs().length).toBe(0);
  });

  it('shows one picture per card in grid', () => {
    render([card(), card({ name: 'Mana Crypt', oracleId: 'oid-crypt' })], { layout: 'grid' });

    expect(imgs().map((i) => i.alt)).toEqual(['Sol Ring', 'Mana Crypt']);
    expect(rows().length).toBe(0);
  });

  it('loads grid images lazily', () => {
    // A hundred card scans is several megabytes, and a phone has a handful on
    // screen. Without this the pane costs the whole deck to open.
    render([card()], { layout: 'grid' });

    expect(imgs()[0].getAttribute('loading')).toBe('lazy');
  });

  // The ladder, in order. Each rung is the answer only when the one above it
  // has nothing to give, so each needs its own case.
  it('uses the URL stored on the card when there is one', () => {
    render([card()], { layout: 'grid' });

    expect(imgs()[0].src).toBe('https://cards.scryfall.io/normal/front/a/b/sol.jpg');
  });

  it('asks Scryfall by oracle id when the stored URL is missing', () => {
    render([card({ imageUrl: null })], { layout: 'grid' });

    expect(imgs()[0].src).toContain('oracleid%3Aoid-sol');
  });

  it('falls back to a named placeholder when there is no id either', () => {
    render([card({ imageUrl: null, oracleId: null })], { layout: 'grid' });

    expect(imgs()[0].src).toContain('data:image/svg+xml');
  });

  it('never asks Scryfall for a basic land the builder invented', () => {
    // `basic-<name>-<n>` is not a Scryfall id, so the lookup cannot succeed and
    // the request is pure waste against a rate-limited endpoint.
    render([card({ name: 'Forest', imageUrl: null, oracleId: 'basic-forest-1' })], { layout: 'grid' });

    expect(imgs()[0].src).toContain('data:image/svg+xml');
    expect(imgs()[0].src).not.toContain('scryfall');
  });

  it('splits the list into type groups, in reading order', () => {
    render([
      card({ name: 'Island', oracleId: 'oid-i', typeLine: 'Basic Land — Island' }),
      card({ name: 'Sol Ring', oracleId: 'oid-s', typeLine: 'Artifact' }),
      card({ name: 'Birds of Paradise', oracleId: 'oid-b', typeLine: 'Creature — Bird' }),
    ]);

    expect(fixture.componentInstance.groups().map((g) => g.type))
      .toEqual(['Creature', 'Artifact', 'Land']);
  });

  it('shows each type with its count', () => {
    render([
      card({ name: 'Island', oracleId: 'oid-i', typeLine: 'Basic Land — Island' }),
      card({ name: 'Forest', oracleId: 'oid-f', typeLine: 'Basic Land — Forest' }),
    ]);

    const head = fixture.nativeElement.querySelector('h3');
    expect(head.textContent).toContain('Land');
    expect(head.textContent).toContain('2');
  });

  it('groups what the filter left, not the whole deck', () => {
    // The headers must agree with the rows under them, or the counts lie.
    render([
      card({ name: 'Island', oracleId: 'oid-i', typeLine: 'Basic Land — Island' }),
      card({ name: 'Sol Ring', oracleId: 'oid-s', typeLine: 'Artifact' }),
    ]);
    fixture.componentInstance.filter.set('island');
    fixture.detectChanges();

    expect(fixture.componentInstance.groups().map((g) => g.type)).toEqual(['Land']);
  });

  it('groups the grid the same way as the list', () => {
    render([
      card({ name: 'Island', oracleId: 'oid-i', typeLine: 'Basic Land — Island' }),
      card({ name: 'Sol Ring', oracleId: 'oid-s', typeLine: 'Artifact' }),
    ], { layout: 'grid' });

    // The name and the count are adjacent spans, so textContent runs them
    // together ("Artifact1"); read the name's own span.
    const heads = Array.from(
      fixture.nativeElement.querySelectorAll('h3 span:first-child') as NodeListOf<HTMLElement>,
    ).map((h) => h.textContent!.trim());
    expect(heads).toEqual(['Artifact', 'Land']);
  });

  it('filters by name', () => {
    render([card(), card({ name: 'Mana Crypt', oracleId: 'oid-crypt' })]);
    fixture.componentInstance.filter.set('crypt');
    fixture.detectChanges();

    expect(fixture.componentInstance.visible().map((c) => c.name)).toEqual(['Mana Crypt']);
  });

  it('filters by type line, not only by name', () => {
    render([card(), card({ name: 'Llanowar Elves', oracleId: 'oid-elf', typeLine: 'Creature — Elf Druid' })]);
    fixture.componentInstance.filter.set('creature');
    fixture.detectChanges();

    expect(fixture.componentInstance.visible().map((c) => c.name)).toEqual(['Llanowar Elves']);
  });

  it('keeps only cards in a combo when asked', () => {
    render([card(), card({ name: 'Basalt Monolith', oracleId: 'oid-b', comboIds: ['spellbook-01'] })]);
    fixture.componentInstance.combosOnly.set(true);
    fixture.detectChanges();

    expect(fixture.componentInstance.visible().map((c) => c.name)).toEqual(['Basalt Monolith']);
  });

  it('says so when the filter matches nothing', () => {
    render([card()]);
    fixture.componentInstance.filter.set('zzz');
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('No card matches this filter');
    expect(rows().length).toBe(0);
  });

  it('lights everything when nothing is selected', () => {
    // null and the empty set are different answers, and this is the null one.
    render([card()], { highlighted: null });

    expect(fixture.componentInstance.isDimmed(card())).toBe(false);
  });

  it('dims every card when a selection matches none', () => {
    render([card()], { highlighted: new Set<string>() });

    expect(fixture.componentInstance.isDimmed(card())).toBe(true);
  });

  it('dims the cards outside the lit set', () => {
    render([card()], { highlighted: new Set(['Basalt Monolith']) });

    expect(fixture.componentInstance.isDimmed(card())).toBe(true);
    expect(fixture.componentInstance.isDimmed(card({ name: 'Basalt Monolith' }))).toBe(false);
  });

  it('reports the card that was tapped, in either layout', () => {
    const seen: string[] = [];
    render([card()]);
    fixture.componentInstance.toggled.subscribe((c) => seen.push(c.name));

    (fixture.nativeElement.querySelector('li') as HTMLElement).click();
    // OnPush: assigning an input by hand does not mark the view dirty.
    fixture.componentRef.setInput('layout', 'grid');
    fixture.detectChanges();
    (fixture.nativeElement.querySelector('button[aria-label]') as HTMLElement).click();

    expect(seen).toEqual(['Sol Ring', 'Sol Ring']);
  });

  it('asks the parent to switch layout rather than switching itself', () => {
    // The parent owns it because the page is laid out differently for each —
    // the grid takes the window, a column of prose keeps a readable measure.
    const seen: string[] = [];
    render([card()]);
    fixture.componentInstance.layoutChange.subscribe((l) => seen.push(l));

    const grid = Array.from(
      fixture.nativeElement.querySelectorAll('button[aria-pressed]') as NodeListOf<HTMLElement>,
    ).find((b) => b.textContent?.trim() === 'grid')!;
    grid.click();

    expect(seen).toEqual(['grid']);
    expect(fixture.componentInstance.layout).toBe('list');
  });

  it('marks the selected card in the grid for a screen reader', () => {
    render([card()], { selectedName: 'Sol Ring', layout: 'grid' });

    expect(fixture.nativeElement.querySelector('button[aria-label]').getAttribute('aria-pressed'))
      .toBe('true');
  });
});
