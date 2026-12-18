import { Component, DestroyRef, effect, inject, input, signal } from '@angular/core';
import { HttpErrorResponse } from '@angular/common/http';
import { MatButtonModule } from '@angular/material/button';
import { RouterLink } from '@angular/router';
import { Observable } from 'rxjs';
import { toProblem } from '../../../core/errors/problem';
import { problemMessage } from '../../catalog/catalog.util';
import { TicketingService, WaitlistStatus } from '../ticketing.service';

/** US-10.1 to US-10.3: join the waitlist of a sold-out event, follow the place in line, and leave. */
@Component({
  selector: 'app-waitlist',
  imports: [RouterLink, MatButtonModule],
  template: `
    <h2 class="subtitle">Waitlist</h2>
    @if (error(); as message) {
      <div class="form-error" role="alert">{{ message }}</div>
    }
    @if (entry(); as w) {
      @switch (w.status) {
        @case ('Waiting') {
          <p class="notice" role="status">
            You are number {{ w.position }} in line for {{ w.seats }} seat(s){{ w.acceptFewer ? ', fewer is fine' : '' }}.
          </p>
          <button mat-stroked-button type="button" [disabled]="busy()" (click)="leave()">Leave the waitlist</button>
        }
        @case ('Offered') {
          <p class="notice" role="status">Seats are being held for you.</p>
          <a mat-flat-button [routerLink]="['/orders', w.offerOrderId]">See the offer and pay</a>
          <button mat-stroked-button type="button" [disabled]="busy()" (click)="leave()">Give the seats back</button>
        }
        @case ('Fulfilled') {
          <p class="notice">You got your seats.</p>
        }
        @case ('Expired') {
          <p class="notice">Your offer ended. You can join the waitlist again.</p>
        }
      }
    }
    @if (!entry() || ['Left', 'Expired', 'Fulfilled', 'Closed'].includes(entry()!.status)) {
      <div class="row">
        <label>
          Seats
          <input type="number" min="1" max="6" [value]="seats()" (input)="seats.set(+$any($event.target).value)" />
        </label>
        <label>
          <input type="checkbox" [checked]="acceptFewer()" (change)="acceptFewer.set($any($event.target).checked)" />
          I accept fewer seats if that is all there is
        </label>
        <button mat-flat-button type="button" [disabled]="busy()" (click)="join()">Join the waitlist</button>
      </div>
    }
  `,
})
export class Waitlist {
  private readonly api = inject(TicketingService);

  readonly eventId = input.required<string>();
  protected readonly entry = signal<WaitlistStatus | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly seats = signal(1);
  protected readonly acceptFewer = signal(false);

  constructor() {
    effect(() => this.load());
    // An offer can arrive at any moment, so the page asks again now and then.
    const timer = setInterval(() => this.load(), 10000);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  protected join(): void {
    this.act(this.api.joinWaitlist(this.eventId(), this.seats(), this.acceptFewer()));
  }

  protected leave(): void {
    this.act(this.api.leaveWaitlist(this.eventId()));
  }

  private act(request: Observable<unknown>): void {
    this.busy.set(true);
    this.error.set(null);
    request.subscribe({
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
    this.api.waitlist(this.eventId()).subscribe({
      next: (entry) => this.entry.set(entry),
      // 404 only means "not on the waitlist yet".
      error: (e: HttpErrorResponse) => (e.status === 404 ? this.entry.set(null) : this.error.set(problemMessage(toProblem(e)))),
    });
  }
}
