import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, catchError, finalize, map, of, shareReplay, tap } from 'rxjs';
import { userFromToken } from './user';

interface AccessTokenResponse {
  accessToken: string;
  expiresAt: string;
}

/**
 * Keeps the access token in memory only (never in localStorage), so a script injected into
 * the page cannot read it after the fact. The refresh token is in an HttpOnly cookie that
 * this code never sees. See docs/decisions/0006-authentication.md.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly accessToken = signal<string | null>(null);
  private refreshInFlight: Observable<string | null> | null = null;

  /** The signed-in user, or null. Screens that read it update by themselves when it changes. */
  readonly user = computed(() => {
    const token = this.accessToken();
    return token ? userFromToken(token) : null;
  });

  readonly isSignedIn = computed(() => this.user() !== null);

  token(): string | null {
    return this.accessToken();
  }

  hasRole(role: string): boolean {
    return this.user()?.roles.includes(role) ?? false;
  }

  register(fullName: string, email: string, password: string): Observable<void> {
    return this.http.post<void>('/api/auth/register', { fullName, email, password });
  }

  login(email: string, password: string): Observable<void> {
    return this.http.post<AccessTokenResponse>('/api/auth/login', { email, password }).pipe(
      tap((response) => this.accessToken.set(response.accessToken)),
      map(() => undefined),
    );
  }

  /**
   * Gets a new access token with the refresh cookie. Callers that ask at the same time share one
   * request: the server accepts each refresh token once, and a second use ends every session.
   * Emits the new token, or null when there is no valid session.
   */
  refresh(): Observable<string | null> {
    this.refreshInFlight ??= this.http.post<AccessTokenResponse>('/api/auth/refresh', null).pipe(
      map((response) => response.accessToken),
      catchError(() => of(null)),
      tap((token) => this.accessToken.set(token)),
      finalize(() => (this.refreshInFlight = null)),
      shareReplay(1),
    );
    return this.refreshInFlight;
  }

  logout(): Observable<void> {
    return this.http.delete<void>('/api/auth/refresh').pipe(
      catchError(() => of(undefined)),
      finalize(() => this.accessToken.set(null)),
    );
  }
}
