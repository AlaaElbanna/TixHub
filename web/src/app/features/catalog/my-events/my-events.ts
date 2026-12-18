import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { Router, RouterLink } from '@angular/router';
import { toProblem } from '../../../core/errors/problem';
import { MyEventSummary, VenueSummary } from '../catalog.models';
import { CatalogService } from '../catalog.service';
import { problemMessage, toIso } from '../catalog.util';

/** US-3.1: an organizer's events, and creating one. */
@Component({
  selector: 'app-my-events',
  imports: [DatePipe, ReactiveFormsModule, RouterLink, MatButtonModule, MatCardModule, MatFormFieldModule,
    MatInputModule, MatSelectModule],
  templateUrl: './my-events.html',
})
export class MyEvents {
  private readonly api = inject(CatalogService);
  private readonly router = inject(Router);

  protected readonly events = signal<MyEventSummary[] | null>(null);
  protected readonly venues = signal<VenueSummary[]>([]);
  protected readonly error = signal<string | null>(null);
  protected readonly form = inject(NonNullableFormBuilder).group({
    venueId: ['', Validators.required],
    title: ['', [Validators.required, Validators.maxLength(200)]],
    description: ['', [Validators.required, Validators.maxLength(4000)]],
    category: ['', [Validators.required, Validators.maxLength(50)]],
    startsAt: ['', Validators.required],
    endsAt: ['', Validators.required],
  });

  constructor() {
    const fail = (e: unknown) => this.error.set(problemMessage(toProblem(e)));
    this.api.myEvents().subscribe({ next: (events) => this.events.set(events), error: fail });
    this.api.myVenues().subscribe({ next: (venues) => this.venues.set(venues), error: fail });
  }

  protected create(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    const { venueId, startsAt, endsAt, ...rest } = this.form.getRawValue();
    this.api.createEvent(venueId, { ...rest, startsAt: toIso(startsAt), endsAt: toIso(endsAt) }).subscribe({
      next: ({ eventId }) => this.router.navigate(['/organizer/events', eventId]),
      error: (e) => this.error.set(problemMessage(toProblem(e))),
    });
  }
}
