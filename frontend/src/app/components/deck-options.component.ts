import { CommonModule, DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, input, output } from '@angular/core';
import { MtgApiService } from '../api/mtg-api.service';
import type { DeckOption } from '../api/api.types';

/**
 * The bracket x strategy grid: one card per buildable deck, not a spreadsheet
 * row.
 *
 * Presentational. It owns its own grouping — which brackets appear and which
 * options sit under each — because both are derived from the one input and
 * nothing outside needs them. It raises `pick` and lets the shell decide what
 * loading an option means.
 *
 * The note about `Score` is part of the component rather than the shell for the
 * same reason the badge in the meta strip is: it is a caveat about these
 * numbers, and numbers without it are misread. Score compares strategies within
 * a bracket but not across them, and it measures card strength rather than deck
 * coherence.
 */
@Component({
  selector: 'app-deck-options',
  standalone: true,
  imports: [CommonModule, DecimalPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div *ngIf="options().length" class="space-y-4">
    <div class="space-y-4">
      <div *ngFor="let b of bracketsInOptions()">
        <div class="flex items-baseline gap-2 mb-2">
          <span class="px-2 py-0.5 rounded border text-xs font-semibold"
                [class.bg-ok]="b <= 2" [class.text-bg]="b <= 2"
                [class.bg-warn]="b === 3"
                [class.bg-accent]="b >= 4">Bracket {{ b }}</span>
          <span class="text-xs text-muted">{{ optionsForBracket(b)[0].bracketLabel }}</span>
        </div>

        <div class="grid grid-cols-1 lg:grid-cols-2 gap-3">
          <div *ngFor="let o of optionsForBracket(b)"
               (click)="pick.emit(o)"
               class="bg-panel border rounded-xl p-3 cursor-pointer transition-colors"
               [class.border-accent]="selected() === o"
               [class.border-border2]="selected() !== o">

            <div class="flex items-baseline justify-between gap-2">
              <div>
                <div class="text-sm">{{ o.strategyName }}</div>
                <div *ngIf="o.strategyKey === 'winners'" class="text-[10px] text-ok">
                  from real winning decks
                </div>
              </div>
              <div class="text-right shrink-0">
                <div class="text-sm text-accent2">{{ o.score | number:'1.3-3' }}</div>
                <div class="text-[10px] text-muted">€{{ o.totalPriceEur | number:'1.0-0' }}</div>
              </div>
            </div>

            <!-- A glimpse of the actual deck. A row of numbers reads as a
                 spreadsheet; the cards make it read as a deck you could play. -->
            <div class="grid grid-cols-8 gap-1 mt-2">
              <!-- Eager: these are eight thumbnails already on screen when the
                   grid renders. Lazy-loading them left ragged holes where the
                   observer had not fired yet, which read as missing cards. -->
              <img *ngFor="let c of o.cards.slice(0, 8)"
                   [src]="c.imageUrl || api.scryfallImageUrl(c.oracleId)"
                   [alt]="c.name" [title]="c.name" loading="eager"
                   class="w-full aspect-[5/7] rounded object-cover bg-bg" />
            </div>

            <div class="flex flex-wrap gap-x-3 gap-y-1 mt-2 text-[11px] text-muted">
              <span>{{ o.quotas.lands }} lands</span>
              <span>{{ o.quotas.ramp }} ramp</span>
              <span>{{ o.quotas.draw }} draw</span>
              <span>{{ o.quotas.removal }} removal</span>
              <span>{{ o.quotas.creatures }} creatures</span>
              <span *ngIf="o.themeMatchCount != null" class="text-accent">
                {{ o.themeMatchCount }}/{{ o.themeCandidateCount }} on-theme
              </span>
            </div>
          </div>
        </div>
      </div>

      <p class="text-[11px] text-muted px-1 leading-snug">
        Click a deck to load its 99 cards below, where you can export or save
        it. Score is the mean card score over nonland cards: it compares
        strategies <em>within</em> a bracket but not across them, since a
        higher bracket may use cards a lower one is forbidden. It also measures
        card strength rather than deck coherence, which is why a ramp-heavy
        profile full of cheap mana rocks can sit below a flashier one.
      </p>
    </div>
    </div>
  `,
})
export class DeckOptionsComponent {
  // Injected rather than passed in: the thumbnails need the image URL
  // helper, and threading a service through an input would be worse.
  readonly api = inject(MtgApiService);

  readonly options = input.required<DeckOption[]>();
  readonly selected = input<DeckOption | null>(null);
  readonly pick = output<DeckOption>();

  readonly bracketsInOptions = computed(
    () => [...new Set(this.options().map(o => o.bracket))].sort((a, b) => a - b),
  );

  optionsForBracket(bracket: number): DeckOption[] {
    return this.options().filter(o => o.bracket === bracket);
  }
}
