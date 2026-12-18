import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { authInterceptor } from './auth.interceptor';
import { AuthService } from './auth.service';

/** Builds an unsigned token whose claims the client can read. */
const fakeToken = (sub: string) =>
  `x.${btoa(JSON.stringify({ sub, email: 'a@b.c', name: 'A', role: 'Customer' }))}.y`;

describe('authInterceptor', () => {
  let http: HttpClient;
  let server: HttpTestingController;
  let auth: AuthService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withInterceptors([authInterceptor])), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpClient);
    server = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);

    auth.login('a@b.c', 'pw').subscribe();
    server.expectOne('/api/auth/login').flush({ accessToken: fakeToken('old'), expiresAt: '' });
  });

  afterEach(() => server.verify());

  it('adds the access token to API calls', () => {
    http.get('/api/admin/users').subscribe();

    expect(server.expectOne('/api/admin/users').request.headers.get('Authorization')).toBe(`Bearer ${fakeToken('old')}`);
  });

  it('refreshes once for requests that fail together, then sends each again with the new token', () => {
    const results: unknown[] = [];
    http.get('/api/admin/a').subscribe((r) => results.push(r));
    http.get('/api/admin/b').subscribe((r) => results.push(r));

    server.expectOne('/api/admin/a').flush(null, { status: 401, statusText: 'Unauthorized' });
    server.expectOne('/api/admin/b').flush(null, { status: 401, statusText: 'Unauthorized' });

    // A second refresh with the same cookie would end every session of the user.
    server.expectOne('/api/auth/refresh').flush({ accessToken: fakeToken('new'), expiresAt: '' });

    for (const url of ['/api/admin/a', '/api/admin/b']) {
      const retry = server.expectOne(url);
      expect(retry.request.headers.get('Authorization')).toBe(`Bearer ${fakeToken('new')}`);
      retry.flush({ ok: url });
    }
    expect(results).toHaveLength(2);
  });

  it('signs the user out when the refresh fails', () => {
    let failed = false;
    http.get('/api/admin/a').subscribe({ error: () => (failed = true) });

    server.expectOne('/api/admin/a').flush(null, { status: 401, statusText: 'Unauthorized' });
    server.expectOne('/api/auth/refresh').flush(null, { status: 401, statusText: 'Unauthorized' });

    expect(failed).toBe(true);
    expect(auth.isSignedIn()).toBe(false);
  });

  it('never sends the access token to the sign-in endpoints', () => {
    http.post('/api/auth/refresh', null).subscribe();

    expect(server.expectOne('/api/auth/refresh').request.headers.has('Authorization')).toBe(false);
  });
});
