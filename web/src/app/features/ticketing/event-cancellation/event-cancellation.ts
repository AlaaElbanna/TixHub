import { CurrencyPipe } from '@angular/common';
import { Component, DestroyRef, effect, inject, input, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { RouterLink } from '@angular/router';
import { toProblem } from '../../../core/errors/problem';
import { problemMessage } from '../../catalog/catalog.util';
import { CancellationProgress, TicketingService } from '../ticketing.service';

/** US-9.2: the refunds of a cancelled event: refunded, pending and failed, with a retry for the failed ones. */
@Component({
  selector: 'app-event-cancellation',
  imports: [CurrencyPipe, RouterLink, MatButtonModule],
  template: `
    <a [routerLink]="['/organizer/events', eventId()]">Back to the event</a>
    <h1 class="title">Cancellation and refunds</h1>
    @if (error(); as message) {
      <div class="form-error" role="alert">{{ message }}</div>
    }
    @if (progress(); as p) {
      <p>
        Status: <strong>{{ p.status === 'Done' ? 'All orders processed' : 'In progress' }}</strong>
      </p>
      <progress [value]="p.refunded" [max]="p.total || 1" aria-label="Refunds done"></progress>
      <p>
        Refunded <strong>{{ p.refunded }}</strong> of {{ p.total }} orders · Pending <strong>{{ p.pending }}</strong> ·
        Failed <strong>{{ p.failed }}</strong>
      </p>

      @if (p.failed > 0) {
        <h2 class="subtitle">Refunds that failed</h2>
        <ul>
          @for (f of p.failures; track f.orderId) {
            <li>Order {{ f.orderId }}: {{ f.amount | currency: 'EGP' : 'code' }}, {{ f.attempts }} attempts. {{ f.lastError }}</li>
          }
        </ul>
        <button mat-flat-button type="button" [disabled]="busy()" (click)="retry()">Retry the failed refunds</button>
      }
    }
  `,
})
export class EventCancellation {
  private readonly api = inject(TicketingService);

  readonly eventId = input.required<string>();
  protected readonly progress = signal<CancellationProgress | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);

  constructor() {
    effect(() => this.load());
    const timer = setInterval(() => this.load(), 10000);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  protected retry(): void {
    this.busy.set(true);
    this.api.retryRefunds(this.eventId()).subscribe({
      next: () => {
        this.busy.set(false);
        this.load();
      },
      error: (e) => {
        this.error.set(problemMessage(toProblem(e)));
        this.busy.set(false);
      },
    });
  }

  private load(): void {
    this.api.cancellationProgress(this.eventId()).subscribe({
      next: (progress) => this.progress.set(progress),
      error: (e) => this.error.set(problemMessage(toProblem(e))),
    });
  }
}
