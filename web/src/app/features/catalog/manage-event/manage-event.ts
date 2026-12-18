import { Component, computed, effect, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatSnackBar } from '@angular/material/snack-bar';
import { RouterLink } from '@angular/router';
import { Observable } from 'rxjs';
import { toProblem } from '../../../core/errors/problem';
import { EventDetailsInput, GateStaffMember, MyEvent } from '../catalog.models';
import { CatalogService } from '../catalog.service';
import { problemMessage, toIso, toLocalInput } from '../catalog.util';

interface CategoryDraft {
  name: string;
  price: number | null;
  earlyBirdPrice: number | null;
}

interface RowChoice {
  section: string;
  row: string;
  category: CategoryDraft | null;
}

/** US-3.2 to US-3.5 and US-1.3: one of the organizer's events. */
@Component({
  selector: 'app-manage-event',
  imports: [FormsModule, RouterLink, MatButtonModule, MatFormFieldModule, MatInputModule, MatSelectModule],
  templateUrl: './manage-event.html',
})
export class ManageEvent {
  private readonly api = inject(CatalogService);
  private readonly snackBar = inject(MatSnackBar);

  readonly eventId = input.required<string>();
  protected readonly event = signal<MyEvent | null>(null);
  protected readonly categories = signal<CategoryDraft[]>([]);
  protected readonly rows = signal<RowChoice[]>([]);
  protected readonly staff = signal<GateStaffMember[]>([]);
  protected readonly error = signal<string | null>(null);
  protected readonly busy = signal(false);

  protected details: EventDetailsInput = { title: '', description: '', category: '', startsAt: '', endsAt: '' };
  protected earlyBirdEndsAt = '';
  protected salesOpenAt = '';
  protected gateEmail = '';

  /** The server decides; this only disables what it would refuse. */
  protected readonly editable = computed(() => {
    const state = this.event()?.state;
    return state === 'Draft' || state === 'Published';
  });

  /** Details and times stay open after sales begin; prices, categories and seats do not. */
  protected readonly detailsEditable = computed(() => {
    const state = this.event()?.state;
    return state === 'Draft' || state === 'Published' || state === 'OnSale' || state === 'SoldOut';
  });

  protected readonly salesOpened = computed(() => {
    const state = this.event()?.state;
    return state === 'OnSale' || state === 'SoldOut';
  });

  constructor() {
    effect(() => this.load(this.eventId()));
  }

  protected load(id: string): void {
    this.api.myEvent(id).subscribe({
      next: (event) => {
        this.details = {
          title: event.title,
          description: event.description,
          category: event.category,
          startsAt: toLocalInput(event.startsAt),
          endsAt: toLocalInput(event.endsAt),
        };
        this.earlyBirdEndsAt = toLocalInput(event.earlyBirdEndsAt);
        this.salesOpenAt = toLocalInput(event.salesOpenAt);
        const drafts = event.categories.map((c) => ({ name: c.name, price: c.price, earlyBirdPrice: c.earlyBirdPrice }));
        this.categories.set(drafts);
        this.api.venue(event.venueId).subscribe({
          next: (venue) => {
            this.rows.set(
              venue.sections.flatMap((s) =>
                s.rows.map((r) => {
                  const index = event.categories.findIndex((c) =>
                    c.rows.some((x) => x.section === s.name && x.row === r.name),
                  );
                  return { section: s.name, row: r.name, category: drafts[index] ?? null };
                }),
              ),
            );
            this.event.set(event);
          },
          error: (e) => this.fail(e),
        });
      },
      error: (e) => this.fail(e),
    });
    this.api.gateStaff(id).subscribe({ next: (staff) => this.staff.set(staff), error: (e) => this.fail(e) });
  }

  protected addCategory(): void {
    this.categories.update((all) => [...all, { name: '', price: null, earlyBirdPrice: null }]);
  }

  protected removeCategory(category: CategoryDraft): void {
    this.categories.update((all) => all.filter((c) => c !== category));
    this.rows.update((rows) => rows.map((r) => (r.category === category ? { ...r, category: null } : r)));
  }

  protected saveDetails(): void {
    const { startsAt, endsAt, ...rest } = this.details;
    if (!startsAt || !endsAt) {
      this.error.set('Choose when the event starts and ends.');
      return;
    }
    this.run(this.api.updateEvent(this.eventId(), { ...rest, startsAt: toIso(startsAt), endsAt: toIso(endsAt) }), 'Details saved.');
  }

  protected saveCategories(): void {
    const categories = this.categories().map((c) => ({
      name: c.name,
      price: c.price ?? 0,
      earlyBirdPrice: c.earlyBirdPrice,
      rows: this.rows().filter((r) => r.category === c).map((r) => ({ section: r.section, row: r.row })),
    }));
    const earlyBirdEndsAt = this.earlyBirdEndsAt ? toIso(this.earlyBirdEndsAt) : null;
    this.run(this.api.setCategories(this.eventId(), { earlyBirdEndsAt, categories }), 'Categories saved.');
  }

  protected setSalesOpening(): void {
    if (!this.salesOpenAt) {
      this.error.set('Choose when sales open.');
      return;
    }
    const at = toIso(this.salesOpenAt);
    this.run(
      this.event()!.state === 'Draft'
        ? this.api.publish(this.eventId(), at)
        : this.api.changeSalesOpening(this.eventId(), at),
      'Saved.',
    );
  }

  protected cancelEvent(): void {
    if (confirm('Cancel this event? This cannot be undone.')) {
      this.run(this.api.cancel(this.eventId()), 'The event is cancelled.');
    }
  }

  protected assign(): void {
    this.run(this.api.assignGateStaff(this.eventId(), this.gateEmail), 'Gate staff assigned.', () => (this.gateEmail = ''));
  }

  protected unassign(member: GateStaffMember): void {
    this.run(this.api.removeGateStaff(this.eventId(), member.userId), 'Removed.');
  }

  private run(call: Observable<void>, message: string, done?: () => void): void {
    this.busy.set(true);
    this.error.set(null);
    call.subscribe({
      next: () => {
        this.busy.set(false);
        done?.();
        this.snackBar.open(message, 'OK', { duration: 4000 });
        this.load(this.eventId());
      },
      error: (e) => this.fail(e),
    });
  }

  private fail(error: unknown): void {
    this.busy.set(false);
    this.error.set(problemMessage(toProblem(error)));
  }
}
