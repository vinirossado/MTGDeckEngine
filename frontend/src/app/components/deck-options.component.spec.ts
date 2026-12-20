import { provideHttpClient } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { DeckOptionsComponent } from './deck-options.component';
import type { CardRecommendation, DeckOption } from '../api/api.types';

/**
 * The bracket x strategy grid.
 *
 * Two things it owns and nothing else does: the grouping, and the caveat about
 * what `Score` means. The caveat matters because the number invites exactly the
 * comparison it does not support — strategies are comparable within a bracket
 * and not across one, since a higher bracket may use cards a lower one is
 * forbidden.
 */
describe('DeckOptionsComponent', () => {
  let fixture: ComponentFixture<DeckOptionsComponent>;

  const option = (over: Partial<DeckOption> = {}): DeckOption => ({
    bracket: 3,
    bracketLabel: 'Clash',
    requestedBracket: 3,
    strategyKey: 'balanced',
    strategyName: 'Balanced',
    strategyDescription: 'A bit of everything.',
    totalPriceEur: 99.82,
    cardCount: 99,
    score: 4.21,
    quotas: {} as DeckOption['quotas'],
    themeMatchCount: null,
    themeCandidateCount: null,
    commanderName: 'Xyris, the Writhing Storm',
    cards: [{ oracleId: 'a', name: 'Sol Ring' } as CardRecommendation],
    bracketDetail: null,
    ...over,
  });

  const render = (options: DeckOption[]): HTMLElement => {
    fixture.componentRef.setInput('options', options);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [DeckOptionsComponent],
      // The thumbnails use the API service's image-URL helper; nothing in these
      // cases issues a request.
      providers: [provideHttpClient()],
    }).compileComponents();
    fixture = TestBed.createComponent(DeckOptionsComponent);
  });

  it('renders nothing at all when there are no options', () => {
    // Not an empty bordered box: the grid is absent until a comparison runs.
    expect(render([]).textContent?.trim()).toBe('');
  });

  it('groups options under each bracket, in ascending order', () => {
    const el = render([
      option({ bracket: 4, strategyKey: 'ramp', strategyName: 'Ramp' }),
      option({ bracket: 2, strategyKey: 'balanced' }),
      option({ bracket: 3, strategyKey: 'interactive', strategyName: 'Interactive' }),
    ]);

    const headings = Array.from(el.textContent!.matchAll(/Bracket (\d)/g)).map(m => m[1]);
    expect(headings).toEqual(['2', '3', '4']);
  });

  it('puts every strategy for a bracket under that bracket', () => {
    const el = render([
      option({ bracket: 3, strategyKey: 'balanced', strategyName: 'Balanced' }),
      option({ bracket: 3, strategyKey: 'ramp', strategyName: 'Ramp' }),
    ]);

    const text = el.textContent!;
    expect((text.match(/Bracket 3/g) ?? []).length).toBe(1);
    expect(text).toContain('Balanced');
    expect(text).toContain('Ramp');
  });

  it('states that Score does not compare across brackets', () => {
    // The caveat travels with the grid. Without it the reader does exactly the
    // comparison the number cannot support.
    const text = render([option()]).textContent!;

    expect(text).toContain('within');
    expect(text.toLowerCase()).toContain('score');
  });

  it('emits the option that was clicked rather than acting on it', () => {
    // The shell decides what loading a deck means; the grid only reports.
    const picked: DeckOption[] = [];
    const wanted = option({ strategyKey: 'ramp', strategyName: 'Ramp' });

    fixture.componentRef.setInput('options', [wanted]);
    fixture.componentInstance.pick.subscribe(o => picked.push(o));
    fixture.detectChanges();

    const clickable = (fixture.nativeElement as HTMLElement)
      .querySelector<HTMLElement>('[class*="cursor-pointer"], button, [class*="rounded-xl"]');
    clickable?.click();

    expect(picked).toEqual([wanted]);
  });

  it('groups by bracket without mutating the input order', () => {
    // The shell holds the same array; sorting it in place would reorder what it
    // shows elsewhere.
    const options = [option({ bracket: 4 }), option({ bracket: 2 })];
    render(options);

    expect(options.map(o => o.bracket)).toEqual([4, 2]);
  });
});
