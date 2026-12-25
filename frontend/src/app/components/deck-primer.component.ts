import { CommonModule } from '@angular/common';
import {
  ChangeDetectionStrategy, Component, OnInit, computed, inject, signal,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { catchError, finalize, of, tap } from 'rxjs';
import { MtgApiService } from '../api/mtg-api.service';
import { groupByCommander, versionLabel } from '../saved-decks';
import { DeckFitComponent } from './deck-fit.component';
import { PrimerCardsComponent, type CardLayout } from './primer-cards.component';
import type {
  DeckPrimerView, PrimerCard, PrimerCombo, PrimerLine, SavedDeckSummary,
} from '../api/api.types';

type Pane = 'cards' | 'combos' | 'plan' | 'fit';

/**
 * A deck you can read at the table, on a phone.
 *
 * Two decisions follow from "on a phone". First, one pane at a time rather than
 * side-by-side panels: a 100-card list and a combo list in the same scroll means
 * reaching the combos costs a hundred rows of scrolling, so Cards / Combos /
 * Plan are tabs and the body never scrolls past what you asked for. Second, the
 * deck arrives by id from the URL — the phone is for reading a deck saved
 * earlier, not for pasting a decklist into a textarea with a thumb.
 *
 * The selection stays one signal shared by every pane. Tapping a card and
 * switching to Combos shows that card's combos lit; the panes agree because
 * there is nothing for them to disagree about.
 */
@Component({
  selector: 'app-deck-primer',
  standalone: true,
  imports: [CommonModule, FormsModule, PrimerCardsComponent, DeckFitComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
<section class="mx-auto w-full space-y-3"
         [class]="wide() ? 'max-w-[110rem]' : 'max-w-3xl'">

  <!-- Saved decks + paste, collapsed once a deck is open. On a phone this is
       the part you touch once a week, so it must not sit above the content. -->
  <details class="rounded-lg border border-slate-700 bg-slate-900/50" [open]="!view()">
    <summary class="cursor-pointer px-4 py-3 text-sm font-medium text-slate-200">
      {{ view() ? 'Open another deck' : 'Open a deck' }}
    </summary>
    <div class="space-y-3 p-4">
      <div *ngIf="saved().length" class="space-y-2">
        <div *ngFor="let g of savedByCommander()">
          <p class="mb-1 flex items-baseline gap-2 text-xs uppercase tracking-wide text-slate-500">
            <span class="truncate">{{ g.name }}</span>
            <span class="shrink-0 text-slate-600">{{ g.decks.length }}</span>
          </p>
          <ul class="divide-y divide-slate-800 rounded border border-slate-800">
            <li *ngFor="let s of g.decks">
              <button class="w-full px-3 py-3 text-left hover:bg-slate-800/60"
                      [class.bg-slate-800]="s.id === openId()"
                      (click)="open(s.id)">
                <span class="block text-sm text-slate-100">{{ s.name }}</span>
                <span class="block text-xs text-slate-500">{{ versionLabel(s) }}</span>
              </button>
            </li>
          </ul>
        </div>
      </div>

      <details class="rounded border border-slate-800">
        <summary class="cursor-pointer px-3 py-2 text-xs text-slate-400">
          Paste a new one
        </summary>
        <div class="space-y-2 p-3">
          <input class="w-full rounded border border-slate-700 bg-slate-950 px-3 py-2 text-sm"
                 placeholder="Deck name"
                 [ngModel]="name()" (ngModelChange)="name.set($event)" />
          <textarea class="h-32 w-full rounded border border-slate-700 bg-slate-950 p-2
                           font-mono text-xs"
                    placeholder="Commander&#10;1 Omarthis, Ghostfire Initiate&#10;&#10;Deck&#10;1 Sol Ring"
                    [ngModel]="deckList()" (ngModelChange)="deckList.set($event)"></textarea>
          <textarea class="h-32 w-full rounded border border-slate-700 bg-slate-950 p-2
                           font-mono text-xs"
                    placeholder="## How do we win?&#10;- Basalt Monolith + Rings of Brighthearth"
                    [ngModel]="primer()" (ngModelChange)="primer.set($event)"></textarea>
          <div class="flex flex-wrap gap-2">
            <button class="rounded bg-slate-700 px-4 py-2 text-sm text-white
                           hover:bg-slate-600 disabled:opacity-40"
                    [disabled]="loading() || !deckList().trim()" (click)="preview()">
              Preview
            </button>
            <button class="rounded bg-emerald-700 px-4 py-2 text-sm text-white
                           hover:bg-emerald-600 disabled:opacity-40"
                    [disabled]="loading() || !deckList().trim() || !name().trim()"
                    (click)="save()">
              Save
            </button>
          </div>
        </div>
      </details>

      <p class="text-xs text-rose-400" *ngIf="error()">{{ error() }}</p>
    </div>
  </details>

  <p class="px-1 text-sm text-slate-400" *ngIf="loading()">Reading…</p>

  <ng-container *ngIf="view() as v">
    <!-- Sticky so the bracket and the tabs survive scrolling a long list. -->
    <div class="sticky top-0 z-10 -mx-1 space-y-2 bg-slate-950/95 px-1 pb-2 pt-1 backdrop-blur">
      <header class="rounded-lg border border-slate-700 bg-slate-900/60 px-3 py-2">
        <h2 class="text-base font-semibold leading-tight text-slate-100">
          {{ v.commanderName ?? 'Deck' }}
        </h2>
        <p class="mt-0.5 flex flex-wrap gap-x-3 text-xs text-slate-400">
          <span>{{ v.cardCount }} cards</span>
          <span>€{{ v.totalPriceEur | number:'1.0-0' }}</span>
          <span *ngIf="v.bracket as b">Bracket {{ b.level }} · {{ b.label }}</span>
          <span>{{ v.combos.length }} combos</span>
        </p>
      </header>

      <div class="flex gap-1 text-sm">
        <button *ngFor="let p of panes()"
                class="flex-1 rounded-lg px-3 py-2 transition-colors"
                [class]="pane() === p
                         ? 'bg-emerald-700 text-white'
                         : 'bg-slate-800 text-slate-300'"
                (click)="pane.set(p)">
          {{ paneLabel(p) }}
        </button>
      </div>

      <button class="w-full rounded border border-slate-700 py-1.5 text-xs text-slate-400"
              *ngIf="selection()" (click)="clear()">
        showing only “{{ selectionLabel() }}” — tap to clear
      </button>

      <!-- Moxfield publishes no write API, so the honest integration is a
           clipboard: this is exactly what its paste-import box expects. -->
      <button class="w-full rounded border border-slate-700 py-1.5 text-xs text-slate-400"
              *ngIf="pane() === 'cards'" (click)="copyList()">
        {{ copied() ? 'copied — paste into Moxfield' : 'copy decklist' }}
      </button>
    </div>

    <p class="rounded border border-amber-700/60 bg-amber-950/40 px-3 py-2 text-xs text-amber-200"
       *ngIf="v.primerOrphans.length && pane() === 'plan'">
      The primer still names {{ v.primerOrphans.join(', ') }}, no longer in this deck.
    </p>

    <!-- CARDS -->
    <mtg-primer-cards *ngIf="pane() === 'cards'"
                      [layout]="layout()"
                      (layoutChange)="layout.set($event)"
                      [cards]="v.cards"
                      [highlighted]="litCardNames()"
                      [selectedName]="selectedCardName()"
                      (toggled)="toggleCard($event)" />

    <!-- COMBOS -->
    <div *ngIf="pane() === 'combos'" class="rounded-lg border border-slate-700 bg-slate-900/40">
      <ul class="divide-y divide-slate-800">
        <li *ngFor="let k of v.combos"
            class="cursor-pointer px-3 py-3 text-sm"
            [class.opacity-30]="isDimmedCombo(k)"
            [class.bg-sky-900]="isSelectedCombo(k)"
            (click)="toggleCombo(k)">
          <div class="flex items-baseline gap-2">
            <span class="rounded px-1 text-[10px] uppercase"
                  [class]="k.source === 'Primer'
                           ? 'bg-emerald-900 text-emerald-200'
                           : 'bg-sky-900 text-sky-200'">{{ k.source }}</span>
            <span class="truncate text-xs text-slate-500" *ngIf="k.section">{{ k.section }}</span>
          </div>
          <p class="mt-1 leading-snug text-slate-100">{{ k.text }}</p>
          <p class="mt-0.5 text-xs text-amber-300" *ngIf="k.missingPieces.length">
            needs {{ k.missingPieces.join(', ') }} — not in this deck
          </p>

          <!-- Steps only while open: they are the useful part and the longest. -->
          <div class="mt-2" *ngIf="isSelectedCombo(k) && k.steps.length">
            <p class="text-xs italic text-amber-200" *ngIf="k.prerequisites">
              needs first: {{ k.prerequisites }}
            </p>
            <ol class="mt-1 list-decimal space-y-1 pl-5 text-xs leading-snug text-slate-300">
              <li *ngFor="let step of k.steps">{{ step }}</li>
            </ol>
          </div>
        </li>
      </ul>
    </div>

    <!-- PLAN -->
    <div *ngIf="pane() === 'plan'" class="space-y-3">
      <section *ngFor="let s of v.sections"
               class="rounded-lg border border-slate-700 bg-slate-900/40 p-3">
        <h3 class="text-sm font-semibold leading-snug text-slate-200" *ngIf="s.title">{{ s.title }}</h3>
        <ul class="mt-1 space-y-1.5">
          <li *ngFor="let l of s.lines" class="text-sm leading-snug"
              [class.opacity-30]="isDimmedLine(l)"
              [class.list-disc]="l.isListItem"
              [class.ml-4]="l.isListItem"
              [class.text-slate-300]="l.isListItem"
              [class.text-slate-400]="!l.isListItem">
            {{ l.text }}
          </li>
        </ul>
      </section>
      <p class="px-1 text-sm text-slate-500" *ngIf="!v.sections.length">
        This deck has no primer saved. The engine does not write one — a primer
        is authored prose, saved with the list.
      </p>
    </div>

    <!-- FIT -->
    <mtg-deck-fit *ngIf="pane() === 'fit' && openId() as id"
                  [savedDeckId]="id"
                  [maxBracket]="v.bracket?.level ?? null" />
  </ng-container>
</section>
`,
})
export class DeckPrimerComponent implements OnInit {
  private readonly api = inject(MtgApiService);

  /**
   * 'fit' is offered only for a deck opened by id, because it works against a
   * saved deck — the list, primer and commander all travel with the id. A
   * pasted preview has none, and asking the pilot to paste the list twice is
   * not a feature.
   */
  panes(): Pane[] {
    return this.openId() ? ['cards', 'combos', 'plan', 'fit'] : ['cards', 'combos', 'plan'];
  }

  readonly openId = signal<string | null>(null);

  /** The saved decks grouped by commander, so versions of one sit together. */
  readonly savedByCommander = computed(() => groupByCommander(this.saved()));

  readonly versionLabel = versionLabel;
  readonly pane = signal<Pane>('cards');
  readonly layout = signal<CardLayout>('list');

  /**
   * The grid earns the whole window; a column of prose does not.
   *
   * Card scans are the one thing here that reward width — the list, the combos
   * and the plan are text, and a line of text 1700 px wide is harder to read,
   * not easier.
   */
  readonly wide = computed(() => this.pane() === 'cards' && this.layout() === 'grid');

  readonly name = signal('');
  readonly deckList = signal('');
  readonly primer = signal('');
  readonly view = signal<DeckPrimerView | null>(null);
  readonly saved = signal<SavedDeckSummary[]>([]);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);


  readonly selection = signal<{ kind: 'card' | 'combo'; id: string } | null>(null);
  readonly copied = signal(false);

  ngOnInit(): void {
    this.api.listSavedDecks().pipe(
      tap((d) => this.saved.set(d)),
      catchError(() => of([])),
    ).subscribe();

    // A deck id in the URL is how the phone gets here: bookmark the link once,
    // open it at the table.
    const id = new URLSearchParams(location.search).get('deck');
    if (id) this.open(id);
  }

  paneLabel(p: Pane): string {
    const v = this.view();
    if (!v) return p;
    if (p === 'cards') return `Cards ${v.cardCount}`;
    if (p === 'combos') return `Combos ${v.combos.length}`;
    if (p === 'fit') return 'Fit';
    return 'Plan';
  }

  open(id: string): void {
    this.openId.set(id);
    this.run(this.api.savedDeckPrimer(id));
    history.replaceState(null, '', `?deck=${encodeURIComponent(id)}`);
  }

  preview(): void {
    this.run(this.api.deckPrimer({
      deckList: this.deckList(),
      primer: this.primer().trim() || null,
    }));
  }

  save(): void {
    this.loading.set(true);
    this.error.set(null);
    this.api.savePrimerDeck({
      name: this.name(),
      deckList: this.deckList(),
      primer: this.primer().trim() || null,
    }).pipe(
      tap((d) => {
        this.saved.update((s) => [
          { ...d, bracketLevel: d.bracket?.level ?? null, bracketLabel: d.bracket?.label ?? null },
          ...s,
        ] as SavedDeckSummary[]);
        this.open(d.id);
      }),
      catchError((e) => { this.error.set(this.message(e)); return of(null); }),
      finalize(() => this.loading.set(false)),
    ).subscribe();
  }

  private run(source: ReturnType<MtgApiService['deckPrimer']>): void {
    this.loading.set(true);
    this.error.set(null);
    source.pipe(
      tap((v) => { this.view.set(v); this.selection.set(null); this.pane.set('cards'); }),
      catchError((e) => { this.error.set(this.message(e)); return of(null); }),
      finalize(() => this.loading.set(false)),
    ).subscribe();
  }

  private message(e: unknown): string {
    const err = e as { error?: { error?: string }; message?: string };
    return err?.error?.error ?? err?.message ?? 'Request failed';
  }

  /**
   * The list in the plain "N Card Name" form every deck site imports, commander
   * in a trailing block. Clipboard rather than an API call because Moxfield
   * publishes no write endpoint.
   */
  copyList(): void {
    const v = this.view();
    if (!v) return;

    const counts = new Map<string, number>();
    for (const c of v.cards) {
      if (c.isCommander) continue;
      counts.set(c.name, (counts.get(c.name) ?? 0) + c.quantity);
    }

    const body = [...counts].map(([n, q]) => `${q} ${n}`).sort().join('\n');
    const commander = v.cards.find((c) => c.isCommander)?.name;
    const text = commander ? `${body}\n\n1 ${commander}\n` : `${body}\n`;

    navigator.clipboard.writeText(text).then(
      () => { this.copied.set(true); setTimeout(() => this.copied.set(false), 2500); },
      () => this.error.set('Clipboard blocked — the browser needs a secure context.'),
    );
  }

  // ---- selection ----

  clear(): void { this.selection.set(null); }

  selectionLabel(): string {
    const s = this.selection();
    if (!s) return '';
    if (s.kind === 'card') return s.id;
    return this.view()?.combos.find((k) => k.id === s.id)?.text ?? s.id;
  }

  toggleCard(c: PrimerCard): void {
    const s = this.selection();
    this.selection.set(
      s?.kind === 'card' && s.id === c.name ? null : { kind: 'card', id: c.name });
  }

  toggleCombo(k: PrimerCombo): void {
    const s = this.selection();
    this.selection.set(
      s?.kind === 'combo' && s.id === k.id ? null : { kind: 'combo', id: k.id });
  }

  /** The selected card's name, or null — what the card pane needs of a selection. */
  readonly selectedCardName = computed(() => {
    const s = this.selection();
    return s?.kind === 'card' ? s.id : null;
  });

  isSelectedCombo(k: PrimerCombo): boolean {
    const s = this.selection();
    return s?.kind === 'combo' && s.id === k.id;
  }

  private readonly activeComboIds = computed<Set<string> | null>(() => {
    const s = this.selection();
    if (!s) return null;
    if (s.kind === 'combo') return new Set([s.id]);
    return new Set(this.view()?.cards.find((c) => c.name === s.id)?.comboIds ?? []);
  });

  private readonly activeCardNames = computed<Set<string> | null>(() => {
    const s = this.selection();
    if (!s) return null;
    if (s.kind === 'card') return new Set([s.id]);
    return new Set(this.view()?.combos.find((k) => k.id === s.id)?.pieces ?? []);
  });

  /**
   * Names the card pane should keep lit, or null when nothing is selected.
   *
   * Computed here rather than in the pane because the rule reads combos: a card
   * stays lit when it is the selection itself, or when it shares a combo with
   * it. Handing the pane the finished set is what lets it stay presentational.
   */
  readonly litCardNames = computed<ReadonlySet<string> | null>(() => {
    const names = this.activeCardNames();
    if (!names) return null;
    const combos = this.activeComboIds();
    const lit = new Set(names);
    for (const c of this.view()?.cards ?? [])
      if (c.comboIds.some((id) => combos?.has(id))) lit.add(c.name);
    return lit;
  });

  isDimmedCombo(k: PrimerCombo): boolean {
    const active = this.activeComboIds();
    return active != null && !active.has(k.id);
  }

  isDimmedLine(l: PrimerLine): boolean {
    const active = this.activeCardNames();
    return active != null && !l.cards.some((n) => active.has(n));
  }
}
