import { CommonModule, DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, Input, inject, signal } from '@angular/core';
import { catchError, finalize, forkJoin, of, tap } from 'rxjs';
import { MtgApiService } from '../api/mtg-api.service';
import type { SavedDeck } from '../api/api.types';
import { diffDecks, diffValue, type DeckDiff, type DiffEntry } from '../deck-diff';
import { cardImageSrc, onCardImageError } from '../card-image';

/**
 * Two saved versions of one commander's deck, side by side.
 *
 * The question a second budget asks is "what did the extra money buy", and the
 * answer is the diff, not the two lists. Both are fetched in one go, because a
 * comparison built from two separate loads can render half of itself.
 */
@Component({
  selector: 'mtg-deck-compare',
  standalone: true,
  imports: [CommonModule, DecimalPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="rounded-lg border border-slate-700 bg-slate-900/40">
      <p class="px-3 py-2 text-xs text-rose-300" *ngIf="error()">{{ error() }}</p>
      <p class="px-3 py-2 text-xs text-slate-500" *ngIf="loading()">Loading both versions…</p>

      <ng-container *ngIf="diff() as d">
        <div class="border-b border-slate-800 px-3 py-2">
          <div class="flex flex-wrap items-baseline gap-x-2 text-sm">
            <span class="text-slate-400">{{ older()?.name }}</span>
            <span class="text-slate-600">→</span>
            <span class="text-slate-100">{{ newer()?.name }}</span>
          </div>
          <p class="mt-1 text-xs text-slate-500">
            {{ d.sharedCopies }} cards in common ·
            <span [class]="d.priceDelta >= 0 ? 'text-amber-300' : 'text-emerald-300'">
              {{ d.priceDelta >= 0 ? '+' : '' }}€{{ d.priceDelta | number:'1.2-2' }}
            </span>
            <span *ngIf="d.cardCountDelta"> · {{ d.cardCountDelta }} cards</span>
            <span *ngIf="d.bracketDelta"> · bracket {{ d.bracketDelta > 0 ? '+' : '' }}{{ d.bracketDelta }}</span>
          </p>
        </div>

        <p class="px-3 py-6 text-center text-sm text-slate-500"
           *ngIf="!d.added.length && !d.removed.length">
          These two versions contain exactly the same cards.
        </p>

        <div class="grid gap-px bg-slate-800 sm:grid-cols-2" *ngIf="d.added.length || d.removed.length">
          <section class="bg-slate-900/60">
            <h4 class="px-3 py-1.5 text-[11px] uppercase tracking-wide text-emerald-300">
              In ({{ copies(d.added) }}) · €{{ value(d.added) | number:'1.2-2' }}
            </h4>
            <ng-container *ngTemplateOutlet="rows; context: { $implicit: d.added }" />
          </section>
          <section class="bg-slate-900/60">
            <h4 class="px-3 py-1.5 text-[11px] uppercase tracking-wide text-rose-300">
              Out ({{ copies(d.removed) }}) · €{{ value(d.removed) | number:'1.2-2' }}
            </h4>
            <ng-container *ngTemplateOutlet="rows; context: { $implicit: d.removed }" />
          </section>
        </div>
      </ng-container>
    </div>

    <ng-template #rows let-list>
      <ul class="divide-y divide-slate-800">
        <li *ngFor="let e of list; trackBy: trackByName"
            class="flex items-center gap-2 px-3 py-1.5 text-sm">
          <img [src]="src(e)" [alt]="e.name" loading="lazy" decoding="async"
               class="h-9 w-7 shrink-0 rounded-sm bg-slate-950 object-cover"
               (error)="onImageError($event)" />
          <span class="min-w-0 flex-1 truncate text-slate-200">
            <span class="text-slate-500" *ngIf="e.copies > 1">{{ e.copies }}× </span>{{ e.name }}
          </span>
          <span class="shrink-0 text-xs text-slate-500">
            {{ e.priceEur != null ? '€' + (e.priceEur * e.copies | number:'1.2-2') : '—' }}
          </span>
        </li>
      </ul>
    </ng-template>
  `,
})
export class DeckCompareComponent {
  /** The two decks to compare. Order does not matter; the older one is found. */
  @Input({ required: true }) set ids(value: readonly [string, string]) {
    this.load(value[0], value[1]);
  }

  private readonly api = inject(MtgApiService);

  readonly older = signal<SavedDeck | null>(null);
  readonly newer = signal<SavedDeck | null>(null);
  readonly diff = signal<DeckDiff | null>(null);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);

  copies = (es: readonly DiffEntry[]) => es.reduce((n, e) => n + e.copies, 0);
  value = diffValue;
  src = (e: DiffEntry) => cardImageSrc(e);
  onImageError = (ev: Event) => onCardImageError(ev);
  trackByName = (_: number, e: DiffEntry) => e.name;

  private load(a: string, b: string): void {
    if (!a || !b || a === b) return;

    this.loading.set(true);
    this.error.set(null);
    forkJoin([this.api.getSavedDeck(a), this.api.getSavedDeck(b)])
      .pipe(
        tap(([x, y]) => {
          // Whichever was saved first is the "before", so the diff reads as a
          // change over time however the two were picked.
          const [older, newer] = x.savedAt <= y.savedAt ? [x, y] : [y, x];
          this.older.set(older);
          this.newer.set(newer);
          this.diff.set(diffDecks(older, newer));
        }),
        catchError((e) => {
          this.error.set(e?.error?.error ?? e?.message ?? 'Could not load both versions.');
          return of(null);
        }),
        finalize(() => this.loading.set(false)),
      )
      .subscribe();
  }
}
