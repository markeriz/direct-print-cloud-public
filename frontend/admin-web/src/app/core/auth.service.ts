import { HttpErrorResponse } from '@angular/common/http';
import { Injectable, signal } from '@angular/core';
import { Router } from '@angular/router';
import { Observable, catchError, finalize, map, of, shareReplay, switchMap, tap, throwError } from 'rxjs';
import { ApiService } from './api.service';
import { AuthResponse } from './models';

@Injectable({ providedIn: 'root' })
export class AuthService {
  readonly authenticated = signal(false);
  readonly organizationId = signal<string | null>(null);
  readonly accessToken = signal<string | null>(null);
  private refreshInFlight: Observable<boolean> | undefined;
  private logoutInFlight: Observable<void> | undefined;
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
    this.accessToken.set(response.accessToken);
    this.organizationId.set(response.organizationId);
    this.authenticated.set(true);
  }

  private clearSession(): void {
    this.accessToken.set(null);
    this.organizationId.set(null);
    this.authenticated.set(false);
  }
}
