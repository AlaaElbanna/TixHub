import { Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { Router, RouterLink } from '@angular/router';
import { toProblem } from '../../../core/errors/problem';
import { VenueSummary } from '../catalog.models';
import { CatalogService } from '../catalog.service';
import { problemMessage } from '../catalog.util';

/** US-2.1: an organizer's venues, and adding one. */
@Component({
  selector: 'app-venues',
  imports: [ReactiveFormsModule, RouterLink, MatButtonModule, MatCardModule, MatFormFieldModule, MatInputModule],
  templateUrl: './venues.html',
})
export class Venues {
  private readonly api = inject(CatalogService);
  private readonly router = inject(Router);

  protected readonly venues = signal<VenueSummary[] | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly form = inject(NonNullableFormBuilder).group({
    name: ['', [Validators.required, Validators.maxLength(150)]],
    address: ['', [Validators.required, Validators.maxLength(300)]],
    city: ['', [Validators.required, Validators.maxLength(100)]],
    capacity: [100, [Validators.required, Validators.min(1), Validators.max(100000)]],
  });

  constructor() {
    this.api.myVenues().subscribe({
      next: (venues) => this.venues.set(venues),
      error: (e) => this.error.set(problemMessage(toProblem(e))),
    });
  }

  protected create(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    this.api.createVenue(this.form.getRawValue()).subscribe({
      next: ({ venueId }) => this.router.navigate(['/organizer/venues', venueId]),
      error: (e) => this.error.set(problemMessage(toProblem(e))),
    });
  }
}
