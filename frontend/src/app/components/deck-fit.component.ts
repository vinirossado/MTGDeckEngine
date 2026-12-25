import { CommonModule, DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, Input, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { catchError, finalize, of, tap } from 'rxjs';
import { MtgApiService } from '../api/mtg-api.service';
import type { DeckFitPlan } from '../api/api.types';

/**
 * "Here are cards I own — where do they go in this deck?"
 *
 * The inverse of the upgrade planner, which starts from what should leave. A
 * pilot holding a box of cards starts from the cards.
 *
 * The response carries two orderings on purpose and this renders both without
 * merging them: coverage answers which slot a card would take, unlocks answers
 * what it turns on, and on a real list they disagreed at both ends. Mixing the
 * two scales is how a confirmed card ends up at the top of a shortlist it does
 * not belong to.
 */
@Component({
  selector: 'mtg-deck-fit',
  standalone: true,
  imports: [CommonModule, FormsModule, DecimalPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="space-y-3">
      <div class="rounded-lg border border-slate-700 bg-slate-900/40 p-3">
        <label class="mb-1 block text-xs uppercase tracking-wide text-slate-500">
          Cards you own — one per line
        </label>
        <textarea rows="5"
                  class="w-full rounded border border-slate-700 bg-slate-950 px-2 py-1.5
                         font-mono text-xs"
                  placeholder="Bruvac the Grandiloquent&#10;Altar of Dementia"
                  [ngModel]="owned()" (ngModelChange)="owned.set($event)"></textarea>
        <button class="mt-2 w-full rounded border border-emerald-700 bg-emerald-900/40 py-2 text-sm
                       text-emerald-200 disabled:opacity-40"
                [disabled]="loading() || !names().length"
                (click)="run()">
          {{ loading() ? 'Checking…' : 'Check fit (' + names().length + ')' }}
        </button>
        <p class="mt-2 text-xs text-rose-300" *ngIf="error()">{{ error() }}</p>
      </div>

      <ng-container *ngIf="plan() as p">
        <p class="px-1 text-xs text-slate-500">
          In €{{ p.addedPriceEur | number:'1.2-2' }} · out €{{ p.removedPriceEur | number:'1.2-2' }}
          <span *ngIf="p.bracketBefore && p.bracketAfter">
            · bracket {{ p.bracketBefore.level }} → {{ p.bracketAfter.level }}
          </span>
        </p>

        <!-- UNLOCKS: what a card turns on. First, because it is the ordering a
             slot score cannot produce. -->
        <section class="rounded-lg border border-sky-900 bg-sky-950/30" *ngIf="p.unlocks.length">
          <h3 class="border-b border-sky-900 px-3 py-1.5 text-[11px] uppercase tracking-wide text-sky-300">
            Unlocks — combos brought within reach
          </h3>
          <div *ngFor="let u of p.unlocks" class="border-b border-sky-900/50 px-3 py-2 text-sm last:border-0">
            <div class="flex items-baseline gap-2">
              <span class="text-slate-100">{{ u.cardName }}</span>
              <span class="ml-auto shrink-0 text-xs text-sky-300">
                {{ u.completes.length }} complete · {{ u.oneCardAway }} one away
              </span>
            </div>
            <div *ngFor="let k of u.completes" class="mt-1 text-xs text-slate-400">
              <p class="text-emerald-300">{{ k.pieces.join(' + ') }}</p>
              <p *ngIf="k.produces.length" class="text-slate-500">{{ k.produces.join(', ') }}</p>
              <ol class="ml-4 list-decimal" *ngIf="k.steps.length">
                <li *ngFor="let s of k.steps">{{ s }}</li>
              </ol>
            </div>
          </div>
        </section>

        <!-- FITS: which slot. -->
        <section class="rounded-lg border border-slate-700 bg-slate-900/40" *ngIf="p.fits.length">
          <h3 class="border-b border-slate-800 px-3 py-1.5 text-[11px] uppercase tracking-wide text-slate-400">
            Coverage — which slot each card would take
          </h3>
          <div *ngFor="let f of p.fits" class="border-b border-slate-800 px-3 py-2 text-sm last:border-0">
            <div class="flex flex-wrap items-baseline gap-x-2">
              <span class="text-slate-100">{{ f.card.name }}</span>
              <span class="text-xs text-slate-500">→ out: {{ f.replaces.name }}</span>
              <span class="ml-auto shrink-0 text-xs text-slate-400">
                cov {{ f.coverage | number:'1.2-2' }} · fit {{ f.deckFit | number:'1.2-2' }}
              </span>
            </div>
            <ul class="mt-0.5 text-xs text-slate-500">
              <li *ngFor="let r of f.rationale">— {{ r }}</li>
            </ul>
          </div>
        </section>

        <!-- MISFITS: the half no ranking can give you. -->
        <section class="rounded-lg border border-slate-700 bg-slate-900/40" *ngIf="p.misfits.length">
          <h3 class="border-b border-slate-800 px-3 py-1.5 text-[11px] uppercase tracking-wide text-slate-400">
            Cannot go in
          </h3>
          <div *ngFor="let m of p.misfits" class="border-b border-slate-800 px-3 py-2 text-sm last:border-0">
            <div class="flex items-baseline gap-2">
              <span class="text-slate-300">{{ m.name }}</span>
              <span class="ml-auto shrink-0 rounded bg-slate-800 px-1 text-[10px] uppercase text-slate-400">
                {{ m.verdict }}
              </span>
            </div>
            <p class="mt-0.5 text-xs text-slate-500">{{ m.reason }}</p>
          </div>
        </section>

        <details class="rounded-lg border border-slate-800 bg-slate-900/30"
                 *ngIf="p.protectedAsComboPiece.length || p.protectedByPrimer.length">
          <summary class="cursor-pointer px-3 py-2 text-xs text-slate-400">
            Held back from being cut
            ({{ p.protectedAsComboPiece.length + p.protectedByPrimer.length }})
          </summary>
          <div class="space-y-1 px-3 pb-3 text-xs text-slate-500">
            <p *ngFor="let c of p.protectedAsComboPiece">
              {{ c.cardName }} — combo piece ({{ c.inAssembled }} assembled, {{ c.inNearMiss }} one away)
            </p>
            <p *ngIf="p.protectedByPrimer.length">
              Named by the primer: {{ p.protectedByPrimer.join(', ') }}
            </p>
          </div>
        </details>

        <p class="px-1 text-xs leading-snug text-slate-500" *ngFor="let n of p.notes">{{ n }}</p>
      </ng-container>
    </div>
  `,
})
export class DeckFitComponent {
  /** The saved deck to fit against. Its list, primer and commander come with it. */
  @Input({ required: true }) savedDeckId = '';
  @Input() maxBracket: number | null = null;

  private readonly api = inject(MtgApiService);

  readonly owned = signal('');
  readonly plan = signal<DeckFitPlan | null>(null);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);

  /** One card per line, blanks dropped — a trailing newline is not a card. */
  names(): string[] {
    return this.owned()
      .split('\n')
      .map((l) => l.trim())
      .filter((l) => l.length > 0);
  }

  run(): void {
    const ownedCards = this.names();
    if (!ownedCards.length || !this.savedDeckId) return;

    this.loading.set(true);
    this.error.set(null);
    this.api
      .deckFit({ deckList: '', savedDeckId: this.savedDeckId, maxBracket: this.maxBracket, ownedCards })
      .pipe(
        tap((p) => this.plan.set(p)),
        catchError((e) => {
          this.error.set(e?.error?.error ?? e?.message ?? 'Request failed.');
          return of(null);
        }),
        finalize(() => this.loading.set(false)),
      )
      .subscribe();
  }
}
