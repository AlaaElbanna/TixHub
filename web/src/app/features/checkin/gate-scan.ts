import { Component, ElementRef, inject, input, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { RouterLink } from '@angular/router';
import { Problem, toProblem } from '../../core/errors/problem';
import { Admission, CheckInService } from './checkin.service';

interface Outcome {
  admitted: boolean;
  message: string;
  detail?: string;
}

const REASONS: Record<string, string> = {
  ticket_not_found: 'Unknown ticket',
  ticket_wrong_event: 'This ticket is for another event',
  ticket_invalid: 'Ticket cancelled or refunded',
  ticket_already_used: 'Already used',
  outside_check_in_window: 'Check-in is not open now',
};

/** US-13.1: scan or type a ticket code and see at once whether to admit the holder. */
@Component({
  selector: 'app-gate-scan',
  imports: [FormsModule, RouterLink, MatButtonModule, MatFormFieldModule, MatInputModule],
  template: `
    <a routerLink="/gate">Back to my events</a>
    <h1 class="title">Check-in</h1>
    <div class="stack">
      <mat-form-field><mat-label>Gate</mat-label><input matInput [(ngModel)]="gate" name="gate" /></mat-form-field>
      <mat-form-field>
        <mat-label>Ticket code</mat-label>
        <input #codeInput matInput [(ngModel)]="code" name="code" autocomplete="off" autofocus
               (keydown.enter)="scan()" />
      </mat-form-field>
      <button mat-flat-button type="button" [disabled]="busy() || !code.trim() || !gate.trim()" (click)="scan()">Scan</button>
    </div>

    @if (outcome(); as o) {
      <div class="result" [class.ok]="o.admitted" [class.bad]="!o.admitted" role="status" aria-live="assertive">
        <strong>{{ o.admitted ? 'ADMIT' : 'DO NOT ADMIT' }}</strong>
        <span>{{ o.message }}</span>
        @if (o.detail) {
          <small>{{ o.detail }}</small>
        }
      </div>
    }
  `,
  styles: `
    .result { display: flex; flex-direction: column; gap: 4px; margin-top: 16px; padding: 16px; border-radius: 8px; font-size: 20px; }
    .ok { background: #c8f2cf; color: #0b3d16; }
    .bad { background: #ffd6d6; color: #6b0b0b; }
  `,
})
export class GateScan {
  private readonly api = inject(CheckInService);
  private readonly codeInput = viewChild<ElementRef<HTMLInputElement>>('codeInput');

  readonly eventId = input.required<string>();
  protected code = '';
  protected gate = 'Gate 1';
  protected readonly busy = signal(false);
  protected readonly outcome = signal<Outcome | null>(null);

  protected scan(): void {
    const code = this.code.trim();
    if (!code || !this.gate.trim() || this.busy()) {
      return;
    }
    this.busy.set(true);
    this.api.scan(this.eventId(), code, this.gate.trim()).subscribe({
      next: (a: Admission) => this.done({ admitted: true, message: `${a.seatLabel} · ${a.eventTitle}` }),
      error: (e) => this.done(this.refusal(toProblem(e))),
    });
  }

  private done(outcome: Outcome): void {
    this.outcome.set(outcome);
    this.busy.set(false);
    this.code = '';
    this.codeInput()?.nativeElement.focus();
  }

  private refusal(problem: Problem): Outcome {
    const details = problem.details as { firstScanAt?: string; firstGate?: string; reason?: string } | undefined;
    if (problem.code === 'ticket_already_used' && details?.firstScanAt) {
      const at = new Date(details.firstScanAt).toLocaleTimeString();
      return { admitted: false, message: REASONS[problem.code], detail: `First scan at ${at}, ${details.firstGate}` };
    }
    if (problem.code === 'ticket_invalid' && details?.reason === 'event_cancelled') {
      return { admitted: false, message: 'The event was cancelled' };
    }
    return { admitted: false, message: REASONS[problem.code] ?? problem.title };
  }
}
