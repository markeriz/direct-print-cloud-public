import { HttpErrorResponse } from '@angular/common/http';
import { Injectable, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Observable, catchError, finalize, map, of, shareReplay, switchMap, tap, throwError } from 'rxjs';
import { ApiService } from './api.service';
import { AuthResponse, OrganizationRole } from './models';

export type AuthorizationState = 'uninitialized' | 'ready' | 'anonymous' | 'forbidden' | 'unavailable';

@Injectable({ providedIn: 'root' })
export class AuthService {
  readonly authenticated = signal(false);
  readonly organizationId = signal<string | null>(null);
  readonly accessToken = signal<string | null>(null);
  readonly userId = signal<string | null>(null);
  readonly organizationRole = signal<OrganizationRole | null>(null);
  readonly authorizationState = signal<AuthorizationState>('uninitialized');
  private refreshInFlight: Observable<boolean> | undefined;
  private logoutInFlight: Observable<void> | undefined;
  private authorizationInFlight: Observable<AuthorizationState> | undefined;
  private loggingOut = false;

  constructor(private api: ApiService, private router: Router) {}

  login(email: string, password: string, organizationId?: string): Observable<void> {
    return this.api.login(email, password, organizationId).pipe(
      tap(response => this.setSession(response)),
      tap(() => void this.router.navigate(['/'])),
      map(() => undefined)
    );
  }

  restoreSession(): Observable<boolean> {
    return this.authenticated() ? of(true) : this.refreshSession();
  }

  initializeAuthorization(): Observable<AuthorizationState> {
    if (this.authorizationState() !== 'uninitialized') {
      return of(this.authorizationState());
    }

    if (!this.authorizationInFlight) {
      this.authorizationInFlight = this.restoreSession().pipe(
        switchMap(restored => restored
          ? this.findCurrentMembershipRole(1).pipe(
            tap(role => this.organizationRole.set(role)),
            map(role => role ? 'ready' as const : 'forbidden' as const)
          )
          : of('anonymous' as const)),
        catchError((error: unknown) => of(this.authorizationFailureState(error))),
        tap(state => {
          if (state !== 'ready') this.clearSession();
          this.authorizationState.set(state);
        }),
        finalize(() => this.authorizationInFlight = undefined),
        shareReplay({ bufferSize: 1, refCount: false })
      );
    }
    return this.authorizationInFlight;
  }

  reloadAuthorization(): Observable<AuthorizationState> {
    if (!this.authenticated()) {
      this.clearSession();
      return of('anonymous');
    }
    this.organizationRole.set(null);
    this.authorizationState.set('uninitialized');
    return this.initializeAuthorization();
  }

  refreshAuthorization(): Observable<AuthorizationState> {
    return this.authorizationState() === 'uninitialized'
      ? this.initializeAuthorization()
      : this.reloadAuthorization();
  }

  canManageOrganization(): boolean {
    return this.organizationRole() === 'Owner' || this.organizationRole() === 'Admin';
  }

  endSessionAfterMembershipDeactivation(): void {
    this.clearSession();
    void this.router.navigate(['/login']);
  }

  refreshSession(): Observable<boolean> {
    if (this.loggingOut) return of(false);
    if (!this.refreshInFlight) {
      this.refreshInFlight = this.api.refresh().pipe(
        tap(response => this.setSession(response)),
        map(() => true),
        catchError((error: unknown) => {
          if (error instanceof HttpErrorResponse && (error.status === 401 || error.status === 403)) {
            if (this.loggingOut) return of(false);
            const wasAuthenticated = this.authenticated();
            this.clearSession();
            if (wasAuthenticated) void this.router.navigate(['/login']);
            return of(false);
          }
          return throwError(() => error);
        }),
        finalize(() => this.refreshInFlight = undefined),
        shareReplay({ bufferSize: 1, refCount: false })
      );
    }
    return this.refreshInFlight;
  }

  logout(): Observable<void> {
    if (!this.logoutInFlight) {
      this.loggingOut = true;
      const refreshSettled = this.refreshInFlight
        ? this.refreshInFlight.pipe(
          map(() => undefined),
          catchError(() => of(undefined))
        )
        : of(undefined);
      this.logoutInFlight = refreshSettled.pipe(
        switchMap(() => this.api.logout()),
        tap(() => {
          this.clearSession();
          void this.router.navigate(['/login']);
        }),
        finalize(() => {
          this.logoutInFlight = undefined;
          this.loggingOut = false;
        }),
        shareReplay({ bufferSize: 1, refCount: false })
      );
    }
    return this.logoutInFlight;
  }

  private setSession(response: AuthResponse): void {
    const contextChanged = this.userId() !== response.userId || this.organizationId() !== response.organizationId;
    this.accessToken.set(response.accessToken);
    this.organizationId.set(response.organizationId);
    this.userId.set(response.userId);
    this.authenticated.set(true);
    if (contextChanged) {
      this.organizationRole.set(null);
      this.authorizationState.set('uninitialized');
    }
  }

  private clearSession(): void {
    this.accessToken.set(null);
    this.organizationId.set(null);
    this.userId.set(null);
    this.organizationRole.set(null);
    this.authenticated.set(false);
    this.authorizationState.set('anonymous');
  }

  private findCurrentMembershipRole(page: number): Observable<OrganizationRole | null> {
    const userId = this.userId();
    if (!userId) return of(null);
    return this.api.memberships(page).pipe(
      switchMap(memberships => {
        const currentMembership = memberships.find(member => member.userId === userId);
        if (currentMembership) {
          if (!currentMembership.isActive) return of(null);
          return of(currentMembership.role === 'Owner' || currentMembership.role === 'Admin' || currentMembership.role === 'User'
            ? currentMembership.role
            : null);
        }
        return memberships.length === 100
          ? this.findCurrentMembershipRole(page + 1)
          : of(null);
      })
    );
  }

  private authorizationFailureState(error: unknown): AuthorizationState {
    if (!(error instanceof HttpErrorResponse)) return 'unavailable';
    if (error.status === 401) return 'anonymous';
    if (error.status === 403) return 'forbidden';
    return 'unavailable';
  }
}
