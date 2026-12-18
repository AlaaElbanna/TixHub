import { HttpErrorResponse } from '@angular/common/http';
import { AbstractControl, FormGroup } from '@angular/forms';

/** The error shape every API error has. See docs/decisions/0005-errors.md and docs/errors.md. */
export interface Problem {
  status: number;
  code: string;
  title: string;
  traceId?: string;
  details?: unknown;
}

/** Turns anything an HTTP call can fail with into a Problem. */
export function toProblem(error: unknown): Problem {
  if (error instanceof HttpErrorResponse) {
    if (error.status === 0) {
      return { status: 0, code: 'network_error', title: 'Cannot reach the server. Check your connection.' };
    }
    const body = error.error;
    if (body && typeof body === 'object' && typeof body.code === 'string') {
      return body as Problem;
    }
    return { status: error.status, code: 'internal_error', title: 'Something went wrong' };
  }
  return { status: 0, code: 'internal_error', title: 'Something went wrong' };
}

/**
 * For validation_failed, puts each message under its own field and returns true. Field names
 * in details match the form control names. Messages for unknown fields are left for the
 * caller to show with the problem title.
 */
export function showFieldErrors(problem: Problem, form: FormGroup): boolean {
  if (problem.code !== 'validation_failed' || !problem.details) {
    return false;
  }
  let shownAll = true;
  for (const [field, messages] of Object.entries(problem.details as Record<string, string[]>)) {
    const control: AbstractControl | null = form.get(field);
    if (control) {
      control.setErrors({ server: messages.join(' ') });
      control.markAsTouched();
    } else {
      shownAll = false;
    }
  }
  return shownAll;
}
