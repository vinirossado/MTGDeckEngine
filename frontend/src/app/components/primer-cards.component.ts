import { CommonModule, DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, EventEmitter, Input, Output, computed, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import type { PrimerCard } from '../api/api.types';
import { cardImageSrc, onCardImageError } from '../card-image';
import { groupByType, type CardTypeGroup } from '../card-types';

export type CardLayout = 'list' | 'grid';

/**
 * The Primer tab's card pane, as a list or as pictures.
 *
 * Both layouts exist because they answer different questions at the table. The
 * list is for finding a card you can already name — a hundred rows of text
 * scroll fast and show role and price side by side. The grid is for the
 * opposite: recognising a card you would know by sight, and reading the art and
 * type line of a deck you did not build.
 *
 * Presentational only. It is handed the cards and the set of names to keep lit,
 * and reports which card was tapped; it knows nothing about combos, which is
 * what keeps the selection rule in one place in the parent.
 */
@Component({
  selector: 'mtg-primer-cards',
  standalone: true,
  imports: [CommonModule, FormsModule, DecimalPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="rounded-lg border border-slate-700 bg-slate-900/40">
      <div class="flex items-center gap-2 border-b border-slate-800 px-3 py-2">
        <input class="min-w-0 flex-1 rounded border border-slate-700 bg-slate-950 px-2 py-1.5 text-sm"
               placeholder="filter" [ngModel]="filter()" (ngModelChange)="filter.set($event)" />
        <label class="flex shrink-0 items-center gap-1 text-xs text-slate-400">
          <input type="checkbox" class="h-4 w-4"
                 [ngModel]="combosOnly()" (ngModelChange)="combosOnly.set($event)" />
          combo
        </label>
        <div class="flex shrink-0 overflow-hidden rounded border border-slate-700">
          <button *ngFor="let l of layouts"
                  type="button"
                  class="px-2 py-1 text-xs"
                  [attr.aria-pressed]="layout === l"
                  [class]="layout === l ? 'bg-slate-700 text-slate-100' : 'text-slate-400'"
                  (click)="layoutChange.emit(l)">{{ l }}</button>
        </div>
      </div>

      <p *ngIf="!visible().length" class="px-3 py-6 text-center text-sm text-slate-500">
        No card matches this filter.
      </p>

      <!-- LIST -->
      <div *ngIf="layout === 'list' && visible().length">
       <div *ngFor="let g of groups(); trackBy: trackByType">
        <h3 class="sticky top-0 z-10 flex items-baseline gap-2 border-y border-slate-800
                   bg-slate-900 px-3 py-1.5 text-[11px] uppercase tracking-wide text-slate-400">
          <span>{{ g.type }}</span>
          <span class="text-slate-600">{{ g.cards.length }}</span>
        </h3>
        <ul class="divide-y divide-slate-800">
        <li *ngFor="let c of g.cards; trackBy: trackByName"
            class="flex cursor-pointer items-baseline gap-2 px-3 py-3 text-sm"
            [class.opacity-30]="isDimmed(c)"
            [class.bg-emerald-900]="isSelected(c)"
            (click)="toggled.emit(c)">
          <span class="w-8 shrink-0 text-[10px] uppercase text-slate-500">{{ c.role.slice(0, 4) }}</span>
          <span class="min-w-0 flex-1 text-slate-100">{{ c.name }}</span>
          <span class="shrink-0 text-xs text-amber-400" *ngIf="c.isGameChanger">GC</span>
          <span class="shrink-0 text-xs text-sky-400" *ngIf="c.comboIds.length">{{ c.comboIds.length }}★</span>
          <span class="shrink-0 text-xs text-slate-500">
            €{{ c.priceEur != null ? (c.priceEur | number:'1.0-2') : '—' }}
          </span>
        </li>
        </ul>
       </div>
      </div>

      <!-- GRID -->
      <div *ngIf="layout === 'grid' && visible().length">
       <div *ngFor="let g of groups(); trackBy: trackByType">
        <h3 class="sticky top-0 z-10 flex items-baseline gap-2 border-y border-slate-800
                   bg-slate-900 px-3 py-1.5 text-[11px] uppercase tracking-wide text-slate-400">
          <span>{{ g.type }}</span>
          <span class="text-slate-600">{{ g.cards.length }}</span>
        </h3>
        <div class="grid gap-2 p-2
                    grid-cols-[repeat(auto-fill,minmax(9rem,1fr))]
                    sm:grid-cols-[repeat(auto-fill,minmax(13rem,1fr))]">
        <button *ngFor="let c of g.cards; trackBy: trackByName"
                type="button"
                class="relative overflow-hidden rounded-lg border text-left"
                [class.opacity-30]="isDimmed(c)"
                [class]="isSelected(c) ? 'border-emerald-500' : 'border-slate-700'"
                [attr.aria-pressed]="isSelected(c)"
                [attr.aria-label]="c.name"
                (click)="toggled.emit(c)">
          <!-- Lazy, because a hundred card scans is several megabytes and a
               phone only ever has a handful of them on screen. -->
          <img [src]="src(c)" [alt]="c.name" loading="lazy" decoding="async"
               class="aspect-[488/680] w-full bg-slate-950 object-cover"
               (error)="onImageError($event)" />
          <span class="absolute left-1 top-1 flex gap-1">
            <span *ngIf="c.isGameChanger"
                  class="rounded bg-amber-500 px-1 text-[10px] font-semibold text-slate-950">GC</span>
            <span *ngIf="c.comboIds.length"
                  class="rounded bg-sky-500 px-1 text-[10px] font-semibold text-slate-950">
              {{ c.comboIds.length }}★
            </span>
          </span>
          <span class="absolute bottom-0 right-0 rounded-tl bg-slate-950/85 px-1 text-[10px] text-slate-300">
            €{{ c.priceEur != null ? (c.priceEur | number:'1.0-2') : '—' }}
          </span>
        </button>
        </div>
       </div>
      </div>
    </div>
  `,
})
export class PrimerCardsComponent {
  @Input({ required: true }) cards: PrimerCard[] = [];

  /**
   * Names to keep lit, or null for "nothing is selected, light everything".
   * Null and the empty set are different answers: empty means a selection is
   * active and matches no card, which must dim the lot.
   */
  @Input() highlighted: ReadonlySet<string> | null = null;
  @Input() selectedName: string | null = null;

  @Output() readonly toggled = new EventEmitter<PrimerCard>();

  /**
   * Owned by the parent, because the page is laid out differently for each:
   * the grid wants the whole window and a column of text wants a readable
   * measure. A child that held it would be deciding its container's width.
   */
  @Input() layout: CardLayout = 'list';
  @Output() readonly layoutChange = new EventEmitter<CardLayout>();

  readonly layouts: CardLayout[] = ['list', 'grid'];
  readonly filter = signal('');
  readonly combosOnly = signal(false);

  private readonly criteria = computed(() => ({
    q: this.filter().trim().toLowerCase(),
    combosOnly: this.combosOnly(),
  }));

  visible(): PrimerCard[] {
    const { q, combosOnly } = this.criteria();
    return this.cards.filter(
      (c) =>
        (!combosOnly || c.comboIds.length > 0) &&
        (!q ||
          c.name.toLowerCase().includes(q) ||
          (c.typeLine ?? '').toLowerCase().includes(q)),
    );
  }

  /** The visible cards, split by type in reading order. */
  groups(): CardTypeGroup<PrimerCard>[] {
    return groupByType(this.visible());
  }

  trackByType = (_: number, g: CardTypeGroup<PrimerCard>) => g.type;

  isSelected = (c: PrimerCard) => c.name === this.selectedName;
  isDimmed = (c: PrimerCard) => this.highlighted != null && !this.highlighted.has(c.name);

  src = (c: PrimerCard) => cardImageSrc(c);
  onImageError = (ev: Event) => onCardImageError(ev);
  trackByName = (_: number, c: PrimerCard) => c.name;
}
