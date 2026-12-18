import { Component, DestroyRef, inject, signal } from '@angular/core';
import { MatCardModule } from '@angular/material/card';
import { toProblem } from '../../../core/errors/problem';
import { problemMessage } from '../../catalog/catalog.util';
import { Ticket, TicketingService } from '../ticketing.service';

/** US-7.2: a customer's tickets, each with its code and QR image. */
@Component({
  selector: 'app-my-tickets',
  imports: [MatCardModule],
  template: `
    <h1 class="title">My tickets</h1>
    @if (error(); as message) {
      <div class="form-error" role="alert">{{ message }}</div>
    }
    <div class="row">
      @for (ticket of tickets(); track ticket.id) {
        <mat-card appearance="outlined" class="item">
          <mat-card-header>
            <mat-card-title>{{ ticket.eventTitle }}</mat-card-title>
            <mat-card-subtitle>Seat {{ ticket.seat }}</mat-card-subtitle>
          </mat-card-header>
          <mat-card-content>
            @if (images()[ticket.id]; as image) {
              <img [src]="image" width="160" height="160" [alt]="'QR code of the ticket for seat ' + ticket.seat" />
            }
            <p class="code">{{ ticket.code }}</p>
          </mat-card-content>
        </mat-card>
      } @empty {
        <p>No tickets yet.</p>
      }
    </div>
  `,
  styles: '.code { font-family: monospace; font-size: 12px; word-break: break-all; max-width: 160px; }',
})
export class MyTickets {
  private readonly api = inject(TicketingService);
  protected readonly tickets = signal<Ticket[]>([]);
  protected readonly images = signal<Record<string, string>>({});
  protected readonly error = signal<string | null>(null);

  constructor() {
    const urls: string[] = [];
    inject(DestroyRef).onDestroy(() => urls.forEach((u) => URL.revokeObjectURL(u)));
    this.api.tickets().subscribe({
      next: (tickets) => {
        this.tickets.set(tickets);
        for (const ticket of tickets) {
          this.api.qr(ticket.id).subscribe((blob) => {
            const url = URL.createObjectURL(blob);
            urls.push(url);
            this.images.update((all) => ({ ...all, [ticket.id]: url }));
          });
        }
      },
      error: (e) => this.error.set(problemMessage(toProblem(e))),
    });
  }
}
