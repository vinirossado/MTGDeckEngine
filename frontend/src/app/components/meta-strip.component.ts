import { CommonModule, PercentPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import type { CommanderMeta, FormatMeta } from '../api/api.types';

/**
 * Tournament numbers for one commander.
 *
 * Presentation only — it reads one object and renders figures, which is why it
 * is not seventy lines in the middle of the root template.
 *
 * The source badge is the part that carries meaning rather than decoration:
 * where the numbers come from changes what they are. The aggregate covers all
 * of EDHTop16's dataset, derived figures only the tournaments this graph
 * ingested, and presenting the two as equivalent would overstate the second.
 */
@Component({
  selector: 'app-commander-meta-strip',
  standalone: true,
  imports: [CommonModule, PercentPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="bg-panel border border-border2 rounded-xl p-4 text-sm">
      <!-- Where the numbers come from changes what they mean: the aggregate
           covers all of EDHTop16, derived figures only the tournaments we
           ingested. Saying so beats presenting them as equivalent. -->
      <div class="flex items-center justify-between mb-3">
        <span class="text-[11px] uppercase tracking-wider text-muted">Tournament meta</span>
        <span class="text-[10px] px-2 py-0.5 rounded border border-border2 text-muted"
              [title]="meta().source === 'EdhTop16Aggregate'
                         ? 'EDHTop16 commander aggregates — covers their whole dataset'
                         : meta().source === 'DerivedFromEntries'
                           ? 'Computed from the tournament decks in this graph — a floor, not the whole meta'
                           : 'No tournament data for this commander'">
          {{ meta().source === 'EdhTop16Aggregate' ? 'EDHTop16'
           : meta().source === 'DerivedFromEntries' ? 'from ingested decks'
           : 'no data' }}
        </span>
      </div>
      <div class="grid grid-cols-2 sm:grid-cols-4 gap-3">
      <div>
        <div class="text-[11px] uppercase text-muted">Entries</div>
        <div class="text-lg text-accent">{{ meta().tournamentEntryCount }}</div>
      </div>
      <div>
        <div class="text-[11px] uppercase text-muted">Top cuts</div>
        <div class="text-lg text-accent2">{{ meta().topCutCount }}</div>
      </div>
      <div>
        <div class="text-[11px] uppercase text-muted">Win rate</div>
        <div class="text-lg text-ok">
          {{ meta().winRate != null ? (meta().winRate | percent:'1.1-1') : '—' }}
        </div>
      </div>
      <div>
        <div class="text-[11px] uppercase text-muted">Meta share</div>
        <div class="text-lg text-warn">
          {{ meta().metaShare != null ? (meta().metaShare | percent:'1.2-2') : '—' }}
        </div>
      </div>
      </div>
    </div>
  `,
})
export class CommanderMetaStripComponent {
  readonly meta = input.required<CommanderMeta>();
}

/** The same strip for a whole format: counts only, no source ambiguity. */
@Component({
  selector: 'app-format-meta-strip',
  standalone: true,
  imports: [CommonModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="bg-panel border border-border2 rounded-xl p-4
                grid grid-cols-2 sm:grid-cols-5 gap-3 text-sm">
      <div>
        <div class="text-[11px] uppercase text-muted">Format</div>
        <div class="text-lg text-accent">{{ meta().format }}</div>
      </div>
      <div>
        <div class="text-[11px] uppercase text-muted">Tournaments</div>
        <div class="text-lg text-accent">{{ meta().tournamentCount }}</div>
      </div>
      <div>
        <div class="text-[11px] uppercase text-muted">Decks</div>
        <div class="text-lg text-accent2">{{ meta().deckCount }}</div>
      </div>
      <div>
        <div class="text-[11px] uppercase text-muted">Top 4 decks</div>
        <div class="text-lg text-ok">{{ meta().top4DeckCount }}</div>
      </div>
      <div>
        <div class="text-[11px] uppercase text-muted">Top 16 decks</div>
        <div class="text-lg text-warn">{{ meta().top16DeckCount }}</div>
      </div>
    </div>
  `,
})
export class FormatMetaStripComponent {
  readonly meta = input.required<FormatMeta>();
}
