import { Observable, Subject } from 'rxjs';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router, UrlTree } from '@angular/router';
import { vi } from 'vitest';
import { AuthService, AuthorizationState } from './auth.service';
import { adminGuard, authGuard } from './auth.guard';

describe('authorization guards', () => {
  let state: Subject<AuthorizationState>;
  let canManage: boolean;
  let auth: {
    initializeAuthorization: ReturnType<typeof vi.fn>;
    refreshAuthorization: ReturnType<typeof vi.fn>;
    canManageOrganization: ReturnType<typeof vi.fn>;
  };

  beforeEach(() => {
    state = new Subject<AuthorizationState>();
    canManage = false;
    auth = {
      initializeAuthorization: vi.fn(() => state.asObservable()),
      refreshAuthorization: vi.fn(() => state.asObservable()),
      canManageOrganization: vi.fn(() => canManage)
    };
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: auth }
      ]
    });
  });

  it('does not authorize an admin route before permission initialization completes', () => {
    const result = TestBed.runInInjectionContext(() => adminGuard(null!, null!));
    expect(result).toBeInstanceOf(Observable);
    if (!(result instanceof Observable)) throw new Error('Expected asynchronous guard result.');

    let decision: unknown;
    result.subscribe(value => decision = value);
    expect(decision).toBeUndefined();
    state.next('ready');

    expect(decision).toBeInstanceOf(UrlTree);
    if (decision instanceof UrlTree) {
      expect(TestBed.inject(Router).serializeUrl(decision)).toBe('/forbidden');
    }
  });

  it('allows the admin route only for Owner or Admin permissions', () => {
    canManage = true;
    const result = TestBed.runInInjectionContext(() => adminGuard(null!, null!));
    if (!(result instanceof Observable)) throw new Error('Expected asynchronous guard result.');

    let decision: unknown;
    result.subscribe(value => decision = value);
    state.next('ready');

    expect(decision).toBe(true);
  });

  it('waits for the refreshed authorization context before rendering protected routes', () => {
    const result = TestBed.runInInjectionContext(() => authGuard(null!, null!));
    if (!(result instanceof Observable)) throw new Error('Expected asynchronous guard result.');

    let decision: unknown;
    result.subscribe(value => decision = value);
    expect(decision).toBeUndefined();
    state.next('ready');
    expect(decision).toBe(true);
    expect(auth.refreshAuthorization).toHaveBeenCalledOnce();
  });

  it('routes invalid or revoked sessions to sign-in with a recovery notice', () => {
    const result = TestBed.runInInjectionContext(() => authGuard(null!, null!));
    if (!(result instanceof Observable)) throw new Error('Expected asynchronous guard result.');

    let decision: unknown;
    result.subscribe(value => decision = value);
    state.next('anonymous');

    expect(decision).toBeInstanceOf(UrlTree);
    if (decision instanceof UrlTree) {
      expect(TestBed.inject(Router).serializeUrl(decision)).toBe('/login?notice=session');
    }
  });
});
