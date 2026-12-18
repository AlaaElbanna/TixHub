import { CurrencyPipe } from '@angular/common';
import { Component, DestroyRef, computed, effect, inject, input, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { RouterLink } from '@angular/router';
import { toProblem } from '../../../core/errors/problem';
import { problemMessage } from '../../catalog/catalog.util';
import { Order, TicketingService } from '../ticketing.service';
import { timeLeft } from '../ticketing.util';

/** US-5.2, US-5.3, US-6.1, US-6.2: the reservation, its countdown, and paying for it. */
@Component({
  selector: 'app-order-page',
  imports: [CurrencyPipe, RouterLink, MatButtonModule, MatCardModule],
  templateUrl: './order-page.html',
})
export class OrderPage {
  private readonly api = inject(TicketingService);

  readonly orderId = input.required<string>();
  protected readonly order = signal<Order | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);

  private readonly now = signal(Date.now());
  private clockOffset = 0;

  protected readonly left = computed(() => {
    const order = this.order();
    return order?.status === 'PendingPayment' ? timeLeft(order.expiresAt, this.now(), this.clockOffset) : null;
  });

  /** A payment the gateway has not finished, so the page keeps asking. */
  protected readonly working = computed(() => ['Charging', 'Paid', 'Refunding'].includes(this.order()?.payment ?? ''));

  constructor() {
    const clock = setInterval(() => this.now.set(Date.now()), 1000);
    const poll = setInterval(() => this.working() && this.load(), 3000);
    inject(DestroyRef).onDestroy(() => {
      clearInterval(clock);
      clearInterval(poll);
    });
    effect(() => this.load());
  }

  protected load(): void {
    this.api.order(this.orderId()).subscribe({
      next: (order) => {
        this.clockOffset = Date.parse(order.serverTime) - Date.now();
        this.order.set(order);
      },
      error: (e) => this.error.set(problemMessage(toProblem(e))),
    });
  }

  protected pay(): void {
    this.busy.set(true);
    this.error.set(null);
    this.api.pay(this.orderId()).subscribe({
      next: () => this.done(),
      error: (e) => {
        this.error.set(problemMessage(toProblem(e)));
        this.done();
      },
    });
  }

  protected downloadPdf(): void {
    this.api.pdf(this.orderId()).subscribe({
      next: (blob) => {
        const url = URL.createObjectURL(blob);
        const link = document.createElement("a");
        link.href = url;
        link.download = "tickets.pdf";
        link.click();
        URL.revokeObjectURL(url);
      },
      error: (e) => this.error.set(problemMessage(toProblem(e))),
    });
  }

  protected readonly confirmingCancel = signal(false);

  protected cancel(): void {
    this.busy.set(true);
    this.error.set(null);
    this.api.cancel(this.orderId()).subscribe({
      next: () => {
        this.confirmingCancel.set(false);
        this.done();
      },
      error: (e) => {
        this.error.set(problemMessage(toProblem(e)));
        this.confirmingCancel.set(false);
        this.done();
      },
    });
  }

  protected release(): void {
    this.busy.set(true);
    this.api.release(this.orderId()).subscribe({
      next: () => this.done(),
      error: (e) => {
        this.error.set(problemMessage(toProblem(e)));
        this.done();
      },
    });
  }

  private done(): void {
    this.busy.set(false);
    this.load();
  }
}
