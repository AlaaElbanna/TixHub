import { Component, effect, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSnackBar } from '@angular/material/snack-bar';
import { toProblem } from '../../../core/errors/problem';
import { SectionLayout, Venue } from '../catalog.models';
import { CatalogService } from '../catalog.service';
import { problemMessage } from '../catalog.util';

/** US-2.2 and US-2.3: the seat layout. The whole layout is saved, with the version it was loaded at. */
@Component({
  selector: 'app-venue-layout',
  imports: [FormsModule, MatButtonModule, MatFormFieldModule, MatInputModule],
  templateUrl: './venue-layout.html',
})
export class VenueLayout {
  private readonly api = inject(CatalogService);
  private readonly snackBar = inject(MatSnackBar);

  readonly venueId = input.required<string>();
  protected readonly venue = signal<Venue | null>(null);
  protected readonly sections = signal<SectionLayout[]>([]);
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);

  constructor() {
    effect(() => this.load(this.venueId()));
  }

  protected seatCount(): number {
    return this.sections().reduce((sum, s) => sum + s.rows.reduce((n, r) => n + (Number(r.seats) || 0), 0), 0);
  }

  protected load(id: string): void {
    this.error.set(null);
    this.api.venue(id).subscribe({
      next: (venue) => {
        this.venue.set(venue);
        this.sections.set(venue.sections);
      },
      error: (e) => this.error.set(problemMessage(toProblem(e))),
    });
  }

  protected addSection(): void {
    this.sections.update((all) => [...all, { name: '', rows: [{ name: '1', seats: 10 }] }]);
  }

  protected removeSection(index: number): void {
    this.sections.update((all) => all.filter((_, i) => i !== index));
  }

  protected addRow(section: SectionLayout): void {
    section.rows.push({ name: `${section.rows.length + 1}`, seats: section.rows.at(-1)?.seats ?? 10 });
  }

  protected removeRow(section: SectionLayout, index: number): void {
    section.rows.splice(index, 1);
  }

  protected save(): void {
    const venue = this.venue()!;
    this.busy.set(true);
    this.error.set(null);
    this.api.saveLayout(venue.id, venue.layoutVersion, this.sections()).subscribe({
      next: ({ seatCount }) => {
        this.busy.set(false);
        this.snackBar.open(`Saved ${seatCount} seats.`, 'OK', { duration: 4000 });
        this.load(venue.id);
      },
      error: (e) => {
        this.busy.set(false);
        this.error.set(problemMessage(toProblem(e)));
      },
    });
  }
}
