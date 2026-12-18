import { CurrencyPipe, DatePipe } from '@angular/common';
import { Component, DestroyRef, effect, inject, input, signal } from '@angular/core';
import { MatCardModule } from '@angular/material/card';
import { RouterLink } from '@angular/router';
import { toProblem } from '../../core/errors/problem';
import { problemMessage } from '../catalog/catalog.util';
import { Sales, SalesService } from './sales.service';

/** US-12.1, US-12.2: tickets sold and revenue per category, and sales per day. */
@Component({
  selector: 'app-sales-dashboard',
  imports: [CurrencyPipe, DatePipe, RouterLink, MatCardModule],
  template: `
    <a [routerLink]="['/organizer/events', eventId()]">Back to the event</a>
    @if (error(); as message) {
      <div class="form-error" role="alert">{{ message }}</div>
    }
    @if (sales(); as s) {
      <h1 class="title">Sales: {{ s.title }}</h1>
      <div class="row">
        <mat-card appearance="outlined" class="item">
          <mat-card-header><mat-card-subtitle>Tickets sold</mat-card-subtitle></mat-card-header>
          <mat-card-content><strong class="figure">{{ s.ticketsSold }}</strong></mat-card-content>
        </mat-card>
        <mat-card appearance="outlined" class="item">
          <mat-card-header><mat-card-subtitle>Revenue</mat-card-subtitle></mat-card-header>
          <mat-card-content><strong class="figure">{{ s.revenue | currency: s.currency : 'code' }}</strong></mat-card-content>
        </mat-card>
      </div>
      <p class="muted">Updated {{ s.asOf | date: 'mediumTime' }}. Figures can be a minute behind.</p>

      <h2 class="subtitle">By ticket category</h2>
      <table class="sales">
        <thead><tr><th scope="col">Category</th><th scope="col">Sold</th><th scope="col">Revenue</th></tr></thead>
        <tbody>
          @for (c of s.categories; track c.categoryId) {
            <tr><td>{{ c.name }}</td><td>{{ c.sold }}</td><td>{{ c.revenue | currency: s.currency : 'code' }}</td></tr>
          }
        </tbody>
      </table>

      <h2 class="subtitle">By day</h2>
      @for (d of s.days; track d.date) {
        <div class="day">
          <span>{{ d.date }}</span>
          <span class="bar" [style.width.px]="barWidth(d.sold)" [attr.aria-hidden]="true"></span>
          <span>{{ d.sold }} tickets, {{ d.revenue | currency: s.currency : 'code' }}</span>
        </div>
      } @empty {
        <p>No sales yet.</p>
      }
    }
  `,
  styles: `
    .figure { font-size: 28px; }
    .muted { color: var(--mat-sys-on-surface-variant); }
    table.sales { border-collapse: collapse; min-width: 320px; }
    table.sales th, table.sales td { text-align: left; padding: 6px 16px 6px 0; }
    .day { display: flex; gap: 12px; align-items: center; margin: 6px 0; }
    .bar { display: inline-block; height: 14px; background: var(--mat-sys-primary); border-radius: 2px; }
  `,
})
export class SalesDashboard {
  private readonly api = inject(SalesService);

  readonly eventId = input.required<string>();
  protected readonly sales = signal<Sales | null>(null);
  protected readonly error = signal<string | null>(null);

  constructor() {
    effect(() => this.load());
    // The figures may lag by a minute, so asking every 30 seconds is enough.
    const timer = setInterval(() => this.load(), 30000);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  protected barWidth(sold: number): number {
    const most = Math.max(1, ...(this.sales()?.days.map((d) => d.sold) ?? [1]));
    return Math.max(4, Math.round((sold / most) * 240));
  }

  private load(): void {
    this.api.sales(this.eventId()).subscribe({
      next: (sales) => this.sales.set(sales),
      error: (e) => this.error.set(problemMessage(toProblem(e))),
    });
  }
}
