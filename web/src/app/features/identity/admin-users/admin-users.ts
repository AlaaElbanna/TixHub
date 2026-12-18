import { Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatChipsModule } from '@angular/material/chips';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatTableModule } from '@angular/material/table';
import { Roles } from '../../../core/auth/user';
import { showFieldErrors, toProblem } from '../../../core/errors/problem';
import { AdminUsersService, UserSummary } from './admin-users.service';

/** US-1.2: an administrator finds a user and grants them the Organizer or Gate Staff role. */
@Component({
  selector: 'app-admin-users',
  imports: [ReactiveFormsModule, MatFormFieldModule, MatInputModule, MatButtonModule, MatTableModule, MatChipsModule],
  templateUrl: './admin-users.html',
  styleUrl: './admin-users.scss',
})
export class AdminUsers {
  private readonly api = inject(AdminUsersService);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly grantable = [Roles.Organizer, Roles.GateStaff];
  protected readonly columns = ['name', 'email', 'roles', 'actions'];

  protected readonly form = inject(NonNullableFormBuilder).group({
    email: ['', [Validators.required, Validators.minLength(2)]],
  });
  protected readonly users = signal<UserSummary[] | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected search(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    this.api.search(this.form.getRawValue().email).subscribe({
      next: (users) => {
        this.users.set(users);
        this.busy.set(false);
      },
      error: (e) => this.fail(e),
    });
  }

  protected grant(user: UserSummary, role: string): void {
    this.busy.set(true);
    this.api.grantRole(user.id, role).subscribe({
      next: () => {
        this.snackBar.open(`${user.fullName} is now ${role}. It shows after they sign in again.`, 'OK', { duration: 5000 });
        this.search();
      },
      error: (e) => this.fail(e),
    });
  }

  private fail(error: unknown): void {
    const problem = toProblem(error);
    if (!showFieldErrors(problem, this.form)) {
      this.error.set(problem.title);
    }
    this.busy.set(false);
  }
}
