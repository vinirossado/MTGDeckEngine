import { CommonModule, DecimalPipe, PercentPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { catchError, of, tap } from 'rxjs';
import { MtgApiService } from './api/mtg-api.service';
import type {
  BudgetDeck,
  CardRecommendation,
  CommanderMeta,
  CommanderPick,
  CommanderSummary,
  DeckOption,
  FormatMeta,
  FormatSummary,
  SavedDeck,
  SavedDeckSummary,
} from './api/api.types';
import { CardGridComponent } from './components/card-grid.component';
import { DeckPrimerComponent } from './components/deck-primer.component';
import { groupByCommander, versionLabel } from './saved-decks';
import { DeckOptionsComponent } from './components/deck-options.component';
import { DiscoverResultsComponent } from './components/discover-results.component';
import {
  CommanderMetaStripComponent,
  FormatMetaStripComponent,
} from './components/meta-strip.component';
import { commanderPresets, formatPresets, type Preset } from './presets';
import { buildDecklistText, countDecklistLines, resolveCommanderName } from './decklist';
import { BRACKET_OPTIONS, THEME_OPTIONS } from './picker-options';

type Mode = 'commander' | 'format' | 'discover' | 'primer';

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [
    CommonModule, FormsModule, DecimalPipe, PercentPipe,
    CardGridComponent, DeckPrimerComponent,
    CommanderMetaStripComponent, FormatMetaStripComponent,
    DeckOptionsComponent, DiscoverResultsComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './app.component.html',
})
export class AppComponent {
  readonly api = inject(MtgApiService);

  readonly commanders = signal<CommanderSummary[]>([]);
  readonly formats    = signal<FormatSummary[]>([]);
  readonly mode       = signal<Mode>('commander');
  readonly slug       = signal<string>('xyris-the-writhing-storm');
  readonly format     = signal<string>('EDH');
  readonly newSlug    = signal<string>('');
  readonly budgetEur  = signal<number>(100);
  readonly status     = signal<string>('');
  readonly meta       = signal<CommanderMeta | null>(null);
  readonly formatMeta = signal<FormatMeta | null>(null);
  readonly cards      = signal<CardRecommendation[]>([]);
  readonly deck       = signal<BudgetDeck | null>(null);
  readonly loading    = signal<boolean>(false);

  // null = no bracket cap (build the strongest deck the budget allows).
  readonly maxBracket  = signal<number | null>(null);
  readonly deckName    = signal<string>('');

  /** Saved decks grouped by commander, so a commander's versions sit together. */
  readonly savedByCommander = computed(() => groupByCommander(this.savedDecks()));

  readonly versionLabel = versionLabel;
  readonly savedDecks  = signal<SavedDeckSummary[]>([]);
  readonly showSaved   = signal<boolean>(false);
  readonly showDecklist = signal<boolean>(false);

  // ---- the bracket x strategy grid ----
  readonly themes = signal<Set<string>>(new Set<string>());

  /** Keys must match DeckTheme.All on the server. */
  readonly themeOptions = THEME_OPTIONS;

  readonly options        = signal<DeckOption[]>([]);
  readonly selectedOption = signal<DeckOption | null>(null);
  readonly copyLabel    = signal<string>('Copy decklist');

  /**
   * The deck rendered as plain "N Card Name" text, commander in a trailing
   * block. Built client-side from the deck already on screen so the button is
   * instant and always matches what is displayed — asking the API to rebuild
   * could return a different list, since prices move between calls.
   */
  readonly decklistText = computed(
    () => this.deck()
      ? buildDecklistText(
          this.deck()!.cards,
          resolveCommanderName(this.deck(), this.slug(), this.commanders()))
      : '',
  );

  readonly decklistLineCount = computed(() => countDecklistLines(this.decklistText()));

  toggleDecklist(): void {
    this.showDecklist.set(!this.showDecklist());
  }

  async copyDecklist(): Promise<void> {
    const text = this.decklistText();
    if (!text) return;
    try {
      await navigator.clipboard.writeText(text);
      this.copyLabel.set('Copied ✓');
    } catch {
      // Clipboard API needs a secure context and permission; fall back to
      // showing the list so the user can select it manually.
      this.showDecklist.set(true);
      this.copyLabel.set('Copy blocked — select below');
    }
    setTimeout(() => this.copyLabel.set('Copy decklist'), 2500);
  }

  downloadDecklist(): void {
    const text = this.decklistText();
    if (!text) return;
    const slug = this.deck()?.commanderSlug ?? 'deck';
    const blob = new Blob([text], { type: 'text/plain;charset=utf-8' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `${slug}.txt`;
    a.click();
    URL.revokeObjectURL(url);
  }

  // ---- discover: which commander should I build? ----
  readonly picks           = signal<CommanderPick[]>([]);
  readonly discoverBracket = signal<number | null>(3);
  readonly discoverBudget  = signal<number | null>(200);
  readonly minDeckCount    = signal<number>(3);

  readonly bracketOptions = BRACKET_OPTIONS;

  readonly title = computed(() => {
    switch (this.mode()) {
      case 'commander': return `MTG Deck Engine — ${this.slug() || '—'}`;
      case 'format':    return `MTG Deck Engine — ${this.format() || '—'} format`;
      default:          return 'MTG Deck Engine — find a commander';
    }
  });

  // Preset queries shown as buttons, defined in ./presets.ts. Each closes over
  // one of this component's runners: the preset picks the filters, the
  // component owns how a query is issued.
  readonly commanderPresets: Preset[] = commanderPresets(f => this.runRecs(f));
  readonly formatPresets: Preset[] = formatPresets(o => this.runFormatStaples(o));

  readonly presets = computed(() =>
    this.mode() === 'commander' ? this.commanderPresets : this.formatPresets,
  );

  constructor() {
    this.refreshCommanderList();
    this.refreshFormatList();
    this.fetchMeta();
    this.refreshSavedDecks();
  }

  setDiscoverBracket(raw: string): void {
    this.discoverBracket.set(raw === '' || raw === 'null' ? null : Number(raw));
  }

  runDiscover(): void {
    this.loading.set(true);
    this.status.set('Searching…');
    this.api.discoverCommanders({
      maxBracket:   this.discoverBracket(),
      maxBudgetEur: this.discoverBudget(),
      minDeckCount: this.minDeckCount(),
      limit:        30,
    }).pipe(
      tap(rows => {
        this.picks.set(rows);
        this.status.set(rows.length
          ? `${rows.length} commanders`
          : 'No commander matches that bracket and budget.');
      }),
      catchError(err => {
        this.status.set(`Error: ${err?.error ?? err?.message ?? err}`);
        this.picks.set([]);
        return of([] as CommanderPick[]);
      }),
    ).subscribe(() => this.loading.set(false));
  }

  /** Jump from a discovered commander straight into building a deck for it. */
  buildFromPick(pick: CommanderPick): void {
    // Partner pairs are keyed "a+b"; the builder works off a single slug, so
    // take the first half rather than sending it a key it cannot resolve.
    this.slug.set(pick.commanderSlug.split('+')[0]);
    this.mode.set('commander');
    this.picks.set([]);
    this.fetchMeta();
    if (pick.minDeckPriceEur) this.budgetEur.set(Math.ceil(pick.minDeckPriceEur));
    this.maxBracket.set(pick.estimatedBracket);
  }

  setMaxBracket(raw: string): void {
    this.maxBracket.set(raw === '' || raw === 'null' ? null : Number(raw));
  }

  // ---- saved decks ----

  refreshSavedDecks(): void {
    this.api.listSavedDecks()
      .pipe(catchError(() => of([] as SavedDeckSummary[])))
      .subscribe(list => this.savedDecks.set(list));
  }

  toggleSaved(): void {
    this.showSaved.set(!this.showSaved());
    if (this.showSaved()) this.refreshSavedDecks();
  }

  /**
   * Build and save in a single request. Doing it in two calls would rebuild the
   * deck server-side and could persist a different list than the one on screen,
   * since prices and tournament data move between calls.
   */
  buildAndSave(): void {
    if (!this.slug()) return;
    const total = this.budgetEur();
    if (!(total > 0)) {
      this.status.set('Enter a budget greater than EUR 0.');
      return;
    }
    this.loading.set(true);
    this.status.set('Building and saving...');
    this.api.buildAndSave({
      commanderSlug:  this.slug(),
      totalBudgetEur: total,
      maxBracket:     this.maxBracket(),
      name:           this.deckName().trim() || null,
    }).pipe(
      tap(d => {
        this.cards.set(d.cards);
        this.deck.set({
          commanderSlug: d.commanderSlug,
          totalPriceEur: d.totalPriceEur,
          cardCount:     d.cardCount,
          cards:         d.cards,
          bracket:       d.bracket,
          commanderName: d.commanderName,
        });
        const bracket = d.bracket ? ` - Bracket ${d.bracket.level} (${d.bracket.label})` : '';
        this.status.set(`Saved "${d.name}" - ${d.cardCount} cards - EUR ${d.totalPriceEur.toFixed(2)}${bracket}`);
        this.deckName.set('');
        this.refreshSavedDecks();
        this.showSaved.set(true);
      }),
      catchError(err => {
        this.status.set(`Save failed: ${err?.error ?? err?.message ?? err}`);
        return of(null);
      }),
    ).subscribe(() => this.loading.set(false));
  }

  openSavedDeck(id: string): void {
    this.loading.set(true);
    this.status.set('Loading deck...');
    this.api.getSavedDeck(id).pipe(
      tap((d: SavedDeck) => {
        this.slug.set(d.commanderSlug);
        this.cards.set(d.cards);
        this.deck.set({
          commanderSlug: d.commanderSlug,
          totalPriceEur: d.totalPriceEur,
          cardCount:     d.cardCount,
          cards:         d.cards,
          bracket:       d.bracket,
          commanderName: d.commanderName,
        });
        const bracket = d.bracket ? ` - Bracket ${d.bracket.level}` : '';
        this.status.set(`${d.name} - ${d.cardCount} cards - EUR ${d.totalPriceEur.toFixed(2)}${bracket}`);
      }),
      catchError(err => {
        this.status.set(`Error: ${err?.message ?? err}`);
        return of(null);
      }),
    ).subscribe(() => this.loading.set(false));
  }

  deleteSavedDeck(id: string, event: Event): void {
    event.stopPropagation();
    this.api.deleteSavedDeck(id).pipe(
      tap(() => {
        this.status.set('Deck deleted.');
        this.refreshSavedDecks();
      }),
      catchError(err => {
        this.status.set(`Delete failed: ${err?.message ?? err}`);
        return of(null);
      }),
    ).subscribe();
  }

  setMode(m: Mode): void {
    if (this.mode() === m) return;
    this.mode.set(m);
    this.cards.set([]);
    this.deck.set(null);
    this.meta.set(null);
    this.formatMeta.set(null);
    this.status.set('');
    this.picks.set([]);
    if (m === 'commander') this.fetchMeta();
    else if (m === 'format') this.fetchFormatMeta();
    else this.runDiscover();
  }

  refreshFormatList(): void {
    this.api.listFormats().subscribe(list => this.formats.set(list));
  }

  pickFormat(f: string): void {
    if (!f) return;
    this.format.set(f);
    this.cards.set([]);
    this.deck.set(null);
    this.formatMeta.set(null);
    this.fetchFormatMeta();
  }

  fetchFormatMeta(): void {
    if (!this.format()) return;
    this.api.formatMeta(this.format()).pipe(catchError(() => of(null)))
      .subscribe(m => this.formatMeta.set(m));
  }

  runFormatStaples(opts: { maxPriceEur?: number; maxPlacement?: number; minDeckCount?: number; limit?: number } = {}): void {
    if (!this.format()) return;
    this.loading.set(true);
    this.deck.set(null);
    this.status.set('Loading…');
    this.api.formatStaples(this.format(), opts).pipe(
      tap(staples => {
        // Adapt FormatStaple → CardRecommendation so the existing grid renders it.
        const adapted: CardRecommendation[] = staples.map(s => ({
          oracleId: s.oracleId,
          name:     s.name,
          category: null,
          inclusionPct: null,
          synergyScore: null,
          priceEur: s.priceEur,
          topCutAppearances: s.deckCount,
          imageUrl: s.imageUrl,
        }));
        this.cards.set(adapted);
        this.status.set(`${adapted.length} cards`);
      }),
      catchError(err => {
        this.status.set(`Error: ${err?.message ?? err}`);
        this.cards.set([]);
        return of(null);
      }),
    ).subscribe(() => this.loading.set(false));
  }

  refreshCommanderList(): void {
    this.api.listCommanders().subscribe(list => this.commanders.set(list));
  }

  pickCommander(s: string): void {
    if (!s) return;
    this.slug.set(s);
    this.cards.set([]);
    this.deck.set(null);
    this.meta.set(null);
    this.fetchMeta();
  }

  fetchMeta(): void {
    if (!this.slug()) return;
    this.api
      .meta(this.slug())
      .pipe(catchError(() => of(null)))
      .subscribe(m => this.meta.set(m));
  }

  runRecs(filters: Parameters<MtgApiService['recommendations']>[1]): void {
    if (!this.slug()) return;
    this.loading.set(true);
    this.deck.set(null);
    this.status.set('Loading…');
    this.api.recommendations(this.slug(), filters)
      .pipe(
        tap(rows => {
          this.cards.set(rows);
          this.status.set(`${rows.length} cards`);
        }),
        catchError(err => {
          this.status.set(`Error: ${err?.message ?? err}`);
          this.cards.set([]);
          return of([]);
        }),
      )
      .subscribe(() => this.loading.set(false));
  }

  /**
   * Fetch the grid rather than a single deck. Twelve builds, each needing a
   * bracket call, so this takes a few seconds — the button says so.
   */
  runCompareOptions(): void {
    if (!this.slug()) return;
    const total = this.budgetEur();
    if (!(total > 0)) {
      this.status.set('Enter a budget greater than EUR 0.');
      return;
    }
    this.loading.set(true);
    this.cards.set([]);
    this.deck.set(null);
    this.options.set([]);
    this.selectedOption.set(null);
    this.status.set('Building options… (a few seconds)');

    // Themes have to reach the grid too — without this the chips silently did
    // nothing here while working on the single build, which is worse than not
    // offering them.
    this.api.buildDeckOptions(this.slug(), total, {
      themes: [...this.themes()].join(',') || undefined,
    }).pipe(
      tap(rows => {
        this.options.set(rows);
        this.status.set(rows.length
          ? `${rows.length} options across ${new Set(rows.map(r => r.bracket)).size} brackets`
          : 'No options could be built within that budget.');
      }),
      catchError(err => {
        this.status.set(`Error: ${err?.error ?? err?.message ?? err}`);
        return of([] as DeckOption[]);
      }),
    ).subscribe(() => this.loading.set(false));
  }

  /** Show one option's actual card list in the grid below. */
  pickOption(option: DeckOption): void {
    this.selectedOption.set(option);
    this.cards.set(option.cards);
    this.deck.set({
      commanderSlug: this.slug(),
      totalPriceEur: option.totalPriceEur,
      cardCount:     option.cardCount,
      cards:         option.cards,
      bracket:       option.bracketDetail,
      commanderName: option.commanderName,
    });
    this.status.set(
      `${option.strategyName} · Bracket ${option.bracket} · ` +
      `${option.cardCount} cards · EUR ${option.totalPriceEur.toFixed(2)}`);
  }

  /** Distinct brackets present, so the template can group without a pipe. */
  toggleTheme(key: string): void {
    const next = new Set(this.themes());
    if (!next.delete(key)) next.add(key);
    this.themes.set(next);
  }

  isThemeOn(key: string): boolean {
    return this.themes().has(key);
  }

  runBuildDeck(budget?: number, perCardCap?: number): void {
    if (!this.slug()) return;
    const total = budget ?? this.budgetEur();
    if (!(total > 0)) {
      this.status.set('Enter a budget greater than €0.');
      return;
    }
    this.loading.set(true);
    this.cards.set([]);
    this.options.set([]);
    this.status.set('Building…');
    this.api.buildDeck(this.slug(), total, perCardCap, this.maxBracket(), [...this.themes()])
      .pipe(
        tap(d => {
          this.deck.set(d);
          this.cards.set(d.cards);
          const bracket = d.bracket ? ` · Bracket ${d.bracket.level} (${d.bracket.label})` : '';
          // Report matches against what was available — "7 cards" alone cannot
          // be read, "7 of 10 on-theme cards in the pool" can.
          const theme = d.themeMatchCount != null
            ? ` · ${d.themeMatchCount} of ${d.themeCandidateCount} on-theme cards available`
            : '';
          this.status.set(`${d.cardCount} cards · €${d.totalPriceEur.toFixed(2)}${bracket}${theme}`);
        }),
        catchError(err => {
          this.status.set(`Error: ${err?.message ?? err}`);
          return of(null);
        }),
      )
      .subscribe(() => this.loading.set(false));
  }

  /**
   * Convert free-form input ("Jaheira, Friend of the Forest" or "JAHEIRA, friend of the forest")
   * into EDHREC's slug format ("jaheira-friend-of-the-forest"). Idempotent on
   * already-correct slugs.
   */
  private toSlug(input: string): string {
    return input
      .toLowerCase()
      .normalize('NFD').replace(/[̀-ͯ]/g, '')   // strip diacritics
      .replace(/['"]/g, '')                                // drop quotes
      .replace(/[^a-z0-9]+/g, '-')                         // collapse non-alphanum to -
      .replace(/^-+|-+$/g, '');                            // trim leading/trailing -
  }

  /** Phase 6a — pull EDHREC + EDHTop16 data for a new commander on demand. */
  ingestNew(): void {
    const slug = this.toSlug(this.newSlug().trim());
    if (!slug) return;
    this.loading.set(true);
    this.status.set(`Ingesting ${slug}… (this can take 30s)`);
    this.api.ingest(slug)
      .pipe(
        tap(s => {
          this.status.set(
            `Ingested ${s.commanderSlug} in ${s.durationMs} ms` +
            (s.edhTop16Ingested ? '' : ' (EDHTop16 skipped)'),
          );
          this.newSlug.set('');
          this.refreshCommanderList();
          this.pickCommander(slug);
        }),
        catchError(err => {
          this.status.set(`Ingest failed: ${err?.error?.error ?? err?.message ?? err}`);
          return of(null);
        }),
      )
      .subscribe(() => this.loading.set(false));
  }
}
