import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';

/** Lets signed-in users through. Others go to the login page, and come back after signing in. */
export const signedInGuard: CanActivateFn = (_route, state) => {
  const auth = inject(AuthService);
  return auth.isSignedIn() || inject(Router).createUrlTree(['/login'], { queryParams: { returnUrl: state.url } });
};

/** Lets through only users who have the role. The server checks again: this only hides the page. */
export const roleGuard =
  (role: string): CanActivateFn =>
  (route, state) => {
    const auth = inject(AuthService);
    if (!auth.isSignedIn()) {
      return signedInGuard(route, state);
    }
    return auth.hasRole(role) || inject(Router).createUrlTree(['/']);
  };

/** Keeps signed-in users away from the login and register pages. */
export const signedOutGuard: CanActivateFn = () =>
  !inject(AuthService).isSignedIn() || inject(Router).createUrlTree(['/']);
