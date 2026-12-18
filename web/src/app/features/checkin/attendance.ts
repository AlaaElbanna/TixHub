import { DatePipe } from '@angular/common';
import { Component, DestroyRef, effect, inject, input, signal } from '@angular/core';
import { MatCardModule } from '@angular/material/card';
import { RouterLink } from '@angular/router';
import { toProblem } from '../../core/errors/problem';
import { problemMessage } from '../catalog/catalog.util';
import { Attendance, CheckInService } from './checkin.service';

/** US-13.2: live attendance of an event. */
@Component({
  selector: 'app-attendance',
  imports: [DatePipe, RouterLink, MatCardModule],
  template: `
    <a [routerLink]="['/organizer/events', eventId()]">Back to the event</a>
    <h1 class="title">Attendance</h1>
    @if (error(); as message) {
      <div class="form-error" role="alert">{{ message }}</div>
    }
    @if (attendance(); as a) {
      <div class="row">
        <mat-card appearance="outlined" class="item">
          <mat-card-header><mat-card-subtitle>Admitted</mat-card-subtitle></mat-card-header>
          <mat-card-content><strong class="figure">{{ a.admitted }} / {{ a.validTickets }}</strong></mat-card-content>
        </mat-card>
        <mat-card appearance="outlined" class="item">
          <mat-card-header><mat-card-subtitle>Refused scans</mat-card-subtitle></mat-card-header>
          <mat-card-content><strong class="figure">{{ a.rejectedScans }}</strong></mat-card-content>
        </mat-card>
      </div>
      <p class="muted">Updated {{ a.at | date: 'mediumTime' }}. Refreshes every 5 seconds.</p>
      <h2 class="subtitle">By gate</h2>
      @for (g of a.gates; track g.gate) {
        <p>{{ g.gate }}: {{ g.admitted }}</p>
      } @empty {
        <p>Nobody has been admitted yet.</p>
      }
    }
  `,
  styles: `
    .figure { font-size: 28px; }
    .muted { color: var(--mat-sys-on-surface-variant); }
  `,
})
export class AttendancePage {
  private readonly api = inject(CheckInService);

  readonly eventId = input.required<string>();
  protected readonly attendance = signal<Attendance | null>(null);
  protected readonly error = signal<string | null>(null);

  constructor() {
    effect(() => this.load());
    const timer = setInterval(() => this.load(), 5000);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  private load(): void {
    this.api.attendance(this.eventId()).subscribe({
      next: (attendance) => {
        this.attendance.set(attendance);
        this.error.set(null);
      },
      error: (e) => this.error.set(problemMessage(toProblem(e))),
    });
  }
}
