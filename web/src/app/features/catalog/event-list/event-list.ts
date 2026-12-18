import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { RouterLink } from '@angular/router';
import { toProblem } from '../../../core/errors/problem';
import { EventPageResult } from '../catalog.models';
import { CatalogService } from '../catalog.service';
import { coverStyle, problemMessage, toIso } from '../catalog.util';

/** US-4.1: upcoming events, filtered by city, category and date. */
@Component({
  selector: 'app-event-list',
  imports: [DatePipe, ReactiveFormsModule, RouterLink, MatButtonModule, MatCardModule, MatFormFieldModule, MatInputModule],
  templateUrl: './event-list.html',
})
export class EventList {
  private readonly api = inject(CatalogService);

  protected readonly form = inject(NonNullableFormBuilder).group({ city: '', category: '', from: '', to: '' });
  protected readonly result = signal<EventPageResult | null>(null);
  protected readonly error = signal<string | null>(null);

  protected readonly cover = coverStyle;

  constructor() {
    this.load(1);
  }

  protected load(page: number): void {
    const { city, category, from, to } = this.form.getRawValue();
    this.error.set(null);
    this.api
      .events({ city, category, from: from && toIso(`${from}T00:00`), to: to && toIso(`${to}T23:59`) }, page)
      .subscribe({
        next: (result) => this.result.set(result),
        error: (e) => this.error.set(problemMessage(toProblem(e))),
      });
  }
}
