import { CurrencyPipe, DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { MatCardModule } from '@angular/material/card';
import { RouterLink } from '@angular/router';
import { toProblem } from '../../../core/errors/problem';
import { problemMessage } from '../../catalog/catalog.util';
import { Order, TicketingService } from '../ticketing.service';

/** US-7.1: a customer's orders with their status and totals. */
@Component({
  selector: 'app-my-orders',
  imports: [CurrencyPipe, DatePipe, RouterLink, MatCardModule],
  template: `
    <h1 class="title">My orders</h1>
    @if (error(); as message) {
      <div class="form-error" role="alert">{{ message }}</div>
    }
    @for (order of orders(); track order.id) {
      <mat-card appearance="outlined" class="item">
        <mat-card-header>
          <mat-card-title><a [routerLink]="['/orders', order.id]">{{ order.eventTitle }}</a></mat-card-title>
          <mat-card-subtitle>
            {{ order.createdAt | date: 'medium' }} · {{ order.status }} · {{ order.total | currency: order.currency : 'code' }}
          </mat-card-subtitle>
        </mat-card-header>
      </mat-card>
    } @empty {
      <p>No orders yet.</p>
    }
  `,
})
export class MyOrders {
  protected readonly orders = signal<Order[]>([]);
  protected readonly error = signal<string | null>(null);

  constructor() {
    inject(TicketingService).orders().subscribe({
      next: (orders) => this.orders.set(orders),
      error: (e) => this.error.set(problemMessage(toProblem(e))),
    });
  }
}
