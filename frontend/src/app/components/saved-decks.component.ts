import { CommonModule } from '@angular/common';
import { ChangeDetectionStrategy, Component, EventEmitter, Input, Output, computed, signal } from '@angular/core';
import type { SavedDeckSummary } from '../api/api.types';
import { groupByCommander, versionLabel } from '../saved-decks';

/**
 * The saved decks, grouped by the commander they were built for.
 *
 * It owns one piece of state nothing else needs: which two versions are picked
 * for comparison. The comparison itself renders in the main pane, so the pair
 * is reported rather than rendered here — a seam in the code is not
 * automatically a seam in the layout, and this one is not.
 */
@Component({
  selector: 'mtg-saved-decks',
  standalone: true,
  imports: [CommonModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
        <section class="bg-panel border border-border2 rounded-xl p-4">
    <div class="flex items-center justify-between mb-2">
      <h2 class="text-xs uppercase tracking-wider text-muted">
        Saved decks ({{ decks.length }})
      </h2>
      <button (click)="open.set(!open())"
              class="text-[11px] text-accent hover:underline">
        {{ open() ? 'Hide' : 'Show' }}
      </button>
    </div>
    <div *ngIf="open()">
      <p *ngIf="decks.length === 0" class="text-[11px] text-muted">
        Nothing saved yet — build a deck and hit “Build &amp; save”.
      </p>
      <!-- Grouped by commander: the reason to save a second deck for one
           commander is almost always a different budget, so the versions
           belong together rather than interleaved with everyone else's. -->
      <div *ngFor="let g of groups()" class="mb-3 last:mb-0">
       <div class="flex items-baseline gap-2 mb-1">
         <h4 class="text-[11px] uppercase tracking-wide text-muted truncate">{{ g.name }}</h4>
         <span class="text-[10px] text-muted/60 shrink-0">{{ g.decks.length }}</span>
       </div>
       <ul class="space-y-1.5">
        <li *ngFor="let d of g.decks"
            (click)="opened.emit(d.id)"
            class="group cursor-pointer bg-bg border border-border2 rounded-lg
                   px-3 py-2 hover:border-accent/50">
          <div class="flex items-start justify-between gap-2">
            <div class="min-w-0">
              <div class="text-sm truncate">{{ d.name }}</div>
              <div class="text-[11px] text-muted">{{ versionLabel(d) }}</div>
              <div class="text-[10px] text-muted/70">{{ d.savedAt | date:'yyyy-MM-dd HH:mm' }}</div>
            </div>
            <div class="flex shrink-0 items-center gap-1.5">
              <button (click)="toggleCompare(d, $event)"
                      [title]="isComparing(d.id) ? 'Remove from comparison' : 'Compare this version'"
                      class="text-[11px] px-1 rounded border"
                      [class]="isComparing(d.id)
                               ? 'border-accent text-accent'
                               : 'border-border2 text-muted opacity-0 group-hover:opacity-100'"
                      *ngIf="g.decks.length > 1">vs</button>
              <button (click)="remove(d.id, $event)"
                      title="Delete this deck"
                      class="opacity-0 group-hover:opacity-100 text-[11px]
                             text-muted hover:text-accent">
                ✕
              </button>
            </div>
          </div>
        </li>
       </ul>
      </div>
    </div>
  </section>
  `,
})
export class SavedDecksComponent {
  @Input({ required: true }) decks: SavedDeckSummary[] = [];
  /** Highlights the deck currently open, when one is. */
  @Input() openId: string | null = null;

  @Output() readonly opened = new EventEmitter<string>();
  @Output() readonly removed = new EventEmitter<string>();
  /** The two versions to compare, or null when fewer than two are picked. */
  @Output() readonly pairChanged = new EventEmitter<[string, string] | null>();

  readonly open = signal(false);
  readonly compareIds = signal<string[]>([]);

  groups = () => groupByCommander(this.decks);
  readonly versionLabel = versionLabel;

  isComparing = (id: string) => this.compareIds().includes(id);

  /**
   * Picking a third drops the oldest pick rather than refusing, so the control
   * never needs a reset. Picking across commanders starts over: a diff of two
   * unrelated lists is every card on both sides and says nothing.
   */
  toggleCompare(deck: SavedDeckSummary, ev: Event): void {
    ev.stopPropagation();
    const first = this.decks.find((d) => d.id === this.compareIds()[0]);
    const base =
      first && first.commanderSlug !== deck.commanderSlug ? [] : this.compareIds();

    const next = base.includes(deck.id)
      ? base.filter((x) => x !== deck.id)
      : [...base, deck.id].slice(-2);

    this.compareIds.set(next);
    this.pairChanged.emit(next.length === 2 ? [next[0], next[1]] : null);
  }

  remove(id: string, ev: Event): void {
    ev.stopPropagation();
    this.compareIds.set(this.compareIds().filter((x) => x !== id));
    this.pairChanged.emit(null);
    this.removed.emit(id);
  }
}
