import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { RouterLink } from '@angular/router';
import { toProblem } from '../../core/errors/problem';
import { problemMessage } from '../catalog/catalog.util';
import { CheckInService, GateEvent } from './checkin.service';

/** US-13.1: the events a gate staff member is assigned to. */
@Component({
  selector: 'app-gate-events',
  imports: [DatePipe, RouterLink, MatButtonModule, MatCardModule],
  template: `
    <h1 class="title">Gate</h1>
    @if (error(); as message) {
      <div class="form-error" role="alert">{{ message }}</div>
    }
    @for (event of events(); track event.id) {
      <mat-card appearance="outlined" class="item">
        <mat-card-header>
          <mat-card-title>{{ event.title }}</mat-card-title>
          <mat-card-subtitle>{{ event.startsAt | date: 'medium' }} · {{ event.venue }}</mat-card-subtitle>
        </mat-card-header>
        <mat-card-actions><a mat-flat-button [routerLink]="['/gate', event.id]">Scan tickets</a></mat-card-actions>
      </mat-card>
    } @empty {
      @if (events() !== null) {
        <p>You are not assigned to any event that is still to come.</p>
      }
    }
  `,
})
export class GateEvents {
  protected readonly events = signal<GateEvent[] | null>(null);
  protected readonly error = signal<string | null>(null);

  constructor() {
    inject(CheckInService).gateEvents().subscribe({
      next: (events) => this.events.set(events),
      error: (e) => this.error.set(problemMessage(toProblem(e))),
    });
  }
}
