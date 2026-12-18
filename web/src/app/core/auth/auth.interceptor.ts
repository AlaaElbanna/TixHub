import { HttpErrorResponse, HttpInterceptorFn, HttpRequest } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, switchMap, throwError } from 'rxjs';
import { AuthService } from './auth.service';

const withToken = (request: HttpRequest<unknown>, token: string | null) =>
  token ? request.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : request;

/**
 * Adds the access token to every API call. When the server answers 401 because the token
 * expired, it refreshes once and sends the same request again.
 */
export const authInterceptor: HttpInterceptorFn = (request, next) => {
  // Calls to /api/auth/ sign in or out. They never carry the access token and never retry.
  if (request.url.startsWith('/api/auth/')) {
    return next(request);
  }

  const auth = inject(AuthService);
  const token = auth.token();

  return next(withToken(request, token)).pipe(
    catchError((error: unknown) => {
      if (!(error instanceof HttpErrorResponse) || error.status !== 401 || !token) {
        return throwError(() => error);
      }

      return auth.refresh().pipe(
        switchMap((newToken) => (newToken ? next(withToken(request, newToken)) : throwError(() => error))),
      );
    }),
  );
};
