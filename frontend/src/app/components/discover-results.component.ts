import { CommonModule, DecimalPipe, PercentPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
import type { CommanderPick } from '../api/api.types';

/**
 * The commanders a bracket and budget turn up, one row each.
 *
 * Presentational: the filters and the request stay in the shell, this renders
 * rows and reports which one was chosen. Split from the root template for size,
 * and the split is clean because nothing here reads anything but `picks`.
 */
@Component({
  selector: 'app-discover-results',
  standalone: true,
  imports: [CommonModule, DecimalPipe, PercentPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div *ngIf="picks().length" class="space-y-2">
      <div *ngFor="let p of picks()"
           class="bg-panel border border-border2 rounded-xl p-3 flex items-center gap-3
                  hover:border-accent/50">
        <img *ngIf="p.imageUrl" [src]="p.imageUrl" [alt]="p.name"
             class="w-12 h-12 rounded object-cover shrink-0" loading="lazy" />
        <div class="min-w-0 flex-1">
          <div class="text-sm truncate">{{ p.name }}</div>
          <div class="text-[11px] text-muted">
            {{ p.deckCount }} tournament decks ·
            {{ p.tournamentWins }}-{{ p.tournamentLosses }} ·
            {{ p.topCutCount }} top cuts
          </div>
        </div>
        <div class="text-right shrink-0">
          <div class="text-sm text-accent2">{{ p.adjustedWinRate | percent:'1.0-1' }}</div>
          <div class="text-[10px] text-muted">
            conf. floor<span *ngIf="p.winRate"> · raw {{ p.winRate | percent:'1.0-0' }}</span>
          </div>
        </div>
        <div class="text-right shrink-0 w-24">
          <div class="text-sm">€{{ p.minDeckPriceEur | number:'1.0-0' }}</div>
          <div class="text-[10px] text-muted">cheapest build</div>
        </div>
        <div class="px-2 py-1 rounded border text-xs shrink-0"
             [class.bg-ok]="p.estimatedBracket <= 2" [class.text-bg]="p.estimatedBracket <= 2"
             [class.bg-warn]="p.estimatedBracket === 3"
             [class.bg-accent]="p.estimatedBracket >= 4"
             [title]="p.maxGameChangers + ' Game Changer(s) in its decks — bracket floor, combos not counted'">
          B{{ p.estimatedBracket }}
        </div>
        <button (click)="chosen.emit(p)"
                class="shrink-0 bg-accent/20 border border-accent/40 text-accent rounded
                       px-3 py-1.5 text-xs hover:bg-accent/30">
          Build
        </button>
      </div>
    </div>

    <!-- A sibling of the list, not a child of it: nested inside the
         the *ngIf="picks().length" wrapper this could never render, which is
         exactly how the extraction first had it. -->
    <p *ngIf="!picks().length && !loading()"
       class="text-sm text-muted text-center py-8">
      Set a bracket and budget, then hit “Find commanders”.
    </p>
  `,
})
export class DiscoverResultsComponent {
  readonly picks = input.required<CommanderPick[]>();
  /** Suppresses the empty-state hint while a search is in flight. */
  readonly loading = input<boolean>(false);
  readonly chosen = output<CommanderPick>();
}
