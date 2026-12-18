import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router } from '@angular/router';
import { vi } from 'vitest';
import { authInterceptor } from './auth.interceptor';
import { AuthService } from './auth.service';
import { AuthResponse, CsrfResponse } from './models';

describe('AuthService', () => {
  let auth: AuthService;
  let http: HttpTestingController;
  let client: HttpClient;
  const navigate = vi.fn().mockResolvedValue(true);
  const csrfResponse: CsrfResponse = {
    headerName: 'RequestVerificationToken',
    formFieldName: '__RequestVerificationToken',
    requestToken: 'csrf-request-token'
  };
  const authResponse: AuthResponse = {
    userId: 'user-id',
    organizationId: 'organization-id',
    accessToken: 'access-token',
    accessTokenExpiresAtUtc: '2026-12-18T10:00:00Z'
  };

  beforeEach(() => {
    navigate.mockClear();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
        { provide: Router, useValue: { navigate } }
      ]
    });
    auth = TestBed.inject(AuthService);
    http = TestBed.inject(HttpTestingController);
    client = TestBed.inject(HttpClient);
  });

  afterEach(() => http.verify());

  it('fetches a CSRF token before login and uses the server-selected organization', () => {
    let completed = false;
    auth.login('user@example.test', 'a-password').subscribe(() => completed = true);

    const csrf = http.expectOne('/api/v1/auth/csrf');
    expect(csrf.request.method).toBe('GET');
    expect(csrf.request.withCredentials).toBe(true);
    csrf.flush(csrfResponse);

    const login = http.expectOne('/api/v1/auth/login');
    expect(login.request.method).toBe('POST');
    expect(login.request.headers.get(csrfResponse.headerName)).toBe(csrfResponse.requestToken);
    expect(login.request.withCredentials).toBe(true);
    login.flush(authResponse);

    expect(completed).toBe(true);
    expect(auth.authenticated()).toBe(true);
    expect(auth.accessToken()).toBe(authResponse.accessToken);
    expect(auth.organizationId()).toBe(authResponse.organizationId);
    expect(navigate).toHaveBeenCalledWith(['/']);
  });

  it('restores a session through CSRF-protected refresh after a page reload', () => {
    let restored = false;
    auth.restoreSession().subscribe(value => restored = value);
    csrfRequest();

    const refresh = http.expectOne('/api/v1/auth/refresh');
    expect(refresh.request.body).toBeNull();
    expect(refresh.request.headers.get(csrfResponse.headerName)).toBe(csrfResponse.requestToken);
    expect(refresh.request.withCredentials).toBe(true);
    refresh.flush(authResponse);

    expect(restored).toBe(true);
    expect(auth.authenticated()).toBe(true);
    expect(auth.organizationId()).toBe(authResponse.organizationId);
  });

  it('shares one rotation across concurrent refresh callers', () => {
    const results: boolean[] = [];
    auth.refreshSession().subscribe(value => results.push(value));
    auth.refreshSession().subscribe(value => results.push(value));
    csrfRequest();

    const refresh = http.expectOne('/api/v1/auth/refresh');
    refresh.flush(authResponse);

    expect(results).toEqual([true, true]);
    expect(auth.accessToken()).toBe(authResponse.accessToken);
  });

  it('revokes the server session before clearing local state on logout', () => {
    establishSession();
    let completed = false;
    auth.logout().subscribe(() => completed = true);
    csrfRequest();
    expect(auth.authenticated()).toBe(true);

    const logout = http.expectOne('/api/v1/auth/logout');
    expect(logout.request.method).toBe('POST');
    expect(logout.request.body).toBeNull();
    expect(logout.request.headers.get(csrfResponse.headerName)).toBe(csrfResponse.requestToken);
    expect(logout.request.withCredentials).toBe(true);
    logout.flush(null, { status: 204, statusText: 'No Content' });

    expect(completed).toBe(true);
    expect(auth.authenticated()).toBe(false);
    expect(auth.accessToken()).toBeNull();
    expect(auth.organizationId()).toBeNull();
    expect(navigate).toHaveBeenLastCalledWith(['/login']);
  });

  it('keeps the session visible when server logout fails', () => {
    establishSession();
    let failed = false;
    auth.logout().subscribe({ error: () => failed = true });
    csrfRequest();

    http.expectOne('/api/v1/auth/logout').flush({}, { status: 500, statusText: 'Server Error' });

    expect(failed).toBe(true);
    expect(auth.authenticated()).toBe(true);
    expect(auth.accessToken()).toBe(authResponse.accessToken);
    expect(navigate).not.toHaveBeenCalledWith(['/login']);
  });

  it('does not clear local state when an in-flight refresh and logout both fail', () => {
    auth.authenticated.set(true);
    auth.accessToken.set(authResponse.accessToken);
    auth.organizationId.set(authResponse.organizationId);
    auth.refreshSession().subscribe();
    let logoutFailed = false;
    auth.logout().subscribe({ error: () => logoutFailed = true });

    csrfRequest();
    http.expectOne('/api/v1/auth/refresh').flush({}, { status: 401, statusText: 'Unauthorized' });
    expect(auth.authenticated()).toBe(true);

    csrfRequest();
    http.expectOne('/api/v1/auth/logout').flush({}, { status: 500, statusText: 'Server Error' });

    expect(logoutFailed).toBe(true);
    expect(auth.authenticated()).toBe(true);
    expect(auth.accessToken()).toBe(authResponse.accessToken);
  });

  it('uses one CSRF-protected refresh to retry concurrent expired-token requests', () => {
    const results: unknown[] = [];
    client.get('/api/v1/organizations/current').subscribe(value => results.push(value));
    client.get('/api/v1/printers').subscribe(value => results.push(value));

    http.expectOne('/api/v1/organizations/current').flush({}, { status: 401, statusText: 'Unauthorized' });
    http.expectOne('/api/v1/printers').flush({}, { status: 401, statusText: 'Unauthorized' });
    csrfRequest();
    http.expectOne('/api/v1/auth/refresh').flush(authResponse);

    const organization = http.expectOne('/api/v1/organizations/current');
    const printers = http.expectOne('/api/v1/printers');
    expect(organization.request.headers.get('Authorization')).toBe('Bearer access-token');
    expect(printers.request.headers.get('Authorization')).toBe('Bearer access-token');
    organization.flush({ id: 'organization-id' });
    printers.flush([]);

    expect(results).toHaveLength(2);
  });

  it('does not attach API credentials to external requests', () => {
    auth.accessToken.set('secret-access-token');
    auth.organizationId.set('organization-id');
    let completed = false;
    client.get('https://external.example.test/resource').subscribe(() => completed = true);

    const request = http.expectOne('https://external.example.test/resource');
    expect(request.request.headers.has('Authorization')).toBe(false);
    expect(request.request.headers.has('X-Organization-Id')).toBe(false);
    expect(request.request.withCredentials).toBe(false);
    request.flush({});

    expect(completed).toBe(true);
  });

  function csrfRequest(): void {
    const csrf = http.expectOne('/api/v1/auth/csrf');
    expect(csrf.request.method).toBe('GET');
    csrf.flush(csrfResponse);
  }

  function establishSession(): void {
    auth.login('user@example.test', 'a-password').subscribe();
    csrfRequest();
    http.expectOne('/api/v1/auth/login').flush(authResponse);
  }
});
