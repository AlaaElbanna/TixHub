import { CurrencyPipe, DatePipe } from '@angular/common';
import { Component, DestroyRef, computed, effect, inject, input, signal } from '@angular/core';
import { MatCardModule } from '@angular/material/card';
import { MatButtonModule } from '@angular/material/button';
import { Waitlist } from '../../ticketing/waitlist/waitlist';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../../../core/auth/auth.service';
import { TicketingService } from '../../ticketing/ticketing.service';
import { toProblem } from '../../../core/errors/problem';
import { EventDetails, SeatMap } from '../catalog.models';
import { CatalogService } from '../catalog.service';
import { coverStyle, problemMessage } from '../catalog.util';

/** US-4.2 and US-4.3: an event's details, prices and seat map. */
@Component({
  selector: 'app-event-page',
  imports: [CurrencyPipe, DatePipe, RouterLink, MatButtonModule, MatCardModule, Waitlist],
  templateUrl: './event-page.html',
})
export class EventPage {
  private readonly api = inject(CatalogService);
  private readonly ticketing = inject(TicketingService);
  private readonly router = inject(Router);
  protected readonly auth = inject(AuthService);
  protected readonly cover = coverStyle;
  protected readonly selected = signal<string[]>([]);
  protected readonly reserving = signal(false);

  readonly eventId = input.required<string>();
  protected readonly event = signal<EventDetails | null>(null);
  protected readonly map = signal<SeatMap | null>(null);
  protected readonly error = signal<string | null>(null);

  private readonly now = signal(Date.now());
  private clockOffset = 0;

  /** Time until sales open, counted by the server's clock rather than this computer's. */
  protected readonly countdown = computed(() => {
    const event = this.event();
    if (!event || event.state !== 'Published') {
      return null;
    }
    const seconds = Math.ceil((Date.parse(event.salesOpenAt) - this.now() - this.clockOffset) / 1000);
    if (seconds <= 0) {
      return null;
    }
    const days = Math.floor(seconds / 86_400);
    const time = new Date((seconds % 86_400) * 1000).toISOString().slice(11, 19);
    return days ? `${days}d ${time}` : time;
  });

  constructor() {
    const timer = setInterval(() => this.now.set(Date.now()), 1000);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));

    effect(() => {
      const id = this.eventId();
      this.api.event(id).subscribe({
        next: (event) => {
          this.clockOffset = Date.parse(event.serverTime) - Date.now();
          this.event.set(event);
        },
        error: (e) => this.error.set(problemMessage(toProblem(e))),
      });
      this.api.seatMap(id).subscribe({ next: (map) => this.map.set(map), error: () => this.map.set(null) });
    });
  }

  protected toggle(seatId: string): void {
    this.selected.update((all) => (all.includes(seatId) ? all.filter((s) => s !== seatId) : all.length < 6 ? [...all, seatId] : all));
  }

  protected reserve(): void {
    this.reserving.set(true);
    this.error.set(null);
    this.ticketing.reserve(this.eventId(), this.selected()).subscribe({
      next: ({ orderId }) => this.router.navigate(["/orders", orderId]),
      error: (e) => {
        this.error.set(problemMessage(toProblem(e)));
        this.reserving.set(false);
        this.selected.set([]);
        this.api.seatMap(this.eventId()).subscribe((map) => this.map.set(map));
      },
    });
  }

  protected categoryName(id: string | null): string {
    return this.event()?.categories.find((c) => c.id === id)?.name ?? '';
  }
}
