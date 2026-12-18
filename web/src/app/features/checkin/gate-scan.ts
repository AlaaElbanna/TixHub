import { Component, DestroyRef, ElementRef, inject, input, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { RouterLink } from '@angular/router';
import { Problem, toProblem } from '../../core/errors/problem';
import { Admission, CheckInService } from './checkin.service';
import { RepeatGuard, decodeQr } from './qr-reader';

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
      @if (cameraSupported) {
        <button mat-stroked-button type="button" [disabled]="!gate.trim() && !cameraOn()" (click)="toggleCamera()">
          {{ cameraOn() ? 'Stop camera' : 'Use camera' }}
        </button>
      } @else {
        <small>The camera needs a secure page (https or localhost). You can still type the code.</small>
      }
      @if (cameraError(); as problem) {
        <div class="form-error" role="alert">{{ problem }}</div>
      }
    </div>
    <video #video class="camera" [class.on]="cameraOn()" playsinline muted aria-label="Camera view"></video>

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
    .camera { display: none; width: 100%; max-width: 420px; margin-top: 16px; border-radius: 8px; background: #000; }
    .camera.on { display: block; }
  `,
})
export class GateScan {
  private readonly api = inject(CheckInService);
  private readonly codeInput = viewChild<ElementRef<HTMLInputElement>>('codeInput');
  private readonly video = viewChild.required<ElementRef<HTMLVideoElement>>('video');
  private stream: MediaStream | null = null;
  private frame = 0;
  private lastRead = 0;
  private readonly guard = new RepeatGuard();
  private readonly canvas = document.createElement('canvas');

  readonly eventId = input.required<string>();
  protected code = '';
  protected gate = 'Gate 1';
  protected readonly busy = signal(false);
  protected readonly outcome = signal<Outcome | null>(null);
  protected readonly cameraOn = signal(false);
  protected readonly cameraError = signal<string | null>(null);
  protected readonly cameraSupported = typeof navigator !== 'undefined' && !!navigator.mediaDevices?.getUserMedia;

  constructor() {
    inject(DestroyRef).onDestroy(() => this.stopCamera());
  }

  protected async toggleCamera(): Promise<void> {
    if (this.cameraOn()) {
      this.stopCamera();
      return;
    }
    this.cameraError.set(null);
    try {
      // The back camera when there is one.
      this.stream = await navigator.mediaDevices.getUserMedia({ video: { facingMode: 'environment' }, audio: false });
    } catch {
      this.cameraError.set('The camera could not be opened. Allow camera access for this page, or type the code.');
      return;
    }
    const video = this.video().nativeElement;
    video.srcObject = this.stream;
    await video.play();
    this.cameraOn.set(true);
    this.frame = requestAnimationFrame(() => void this.read());
  }

  private stopCamera(): void {
    cancelAnimationFrame(this.frame);
    this.stream?.getTracks().forEach((t) => t.stop());
    this.stream = null;
    this.cameraOn.set(false);
  }

  /** Looks at the camera about 8 times a second, and not at all while a scan is waiting for its answer. */
  private async read(): Promise<void> {
    if (!this.cameraOn()) {
      return;
    }
    const now = performance.now();
    const video = this.video().nativeElement;
    if (!this.busy() && now - this.lastRead > 120 && video.videoWidth > 0) {
      this.lastRead = now;
      const scale = Math.min(1, 640 / video.videoWidth);
      this.canvas.width = Math.round(video.videoWidth * scale);
      this.canvas.height = Math.round(video.videoHeight * scale);
      const context = this.canvas.getContext('2d', { willReadFrequently: true });
      context?.drawImage(video, 0, 0, this.canvas.width, this.canvas.height);
      const image = context?.getImageData(0, 0, this.canvas.width, this.canvas.height);
      const code = image ? await decodeQr(image.data, image.width, image.height) : null;
      if (code && this.gate.trim() && !this.busy() && this.guard.accept(code, performance.now())) {
        this.code = code;
        this.scan();
      }
    }
    if (this.cameraOn()) {
      this.frame = requestAnimationFrame(() => void this.read());
    }
  }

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
