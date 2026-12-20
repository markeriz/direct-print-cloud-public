import { Component, DestroyRef, OnInit } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { MatToolbarModule } from '@angular/material/toolbar';
import { MatSidenavModule } from '@angular/material/sidenav';
import { MatListModule } from '@angular/material/list';
import { MatIconModule } from '@angular/material/icon';
import { MatButtonModule } from '@angular/material/button';
import { finalize } from 'rxjs';
import { BreakpointObserver } from '@angular/cdk/layout';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { AuthService } from '../core/auth.service';
import { apiErrorMessage } from '../core/api-error';

@Component({
  standalone: true,
  imports: [RouterOutlet, RouterLink, RouterLinkActive, MatToolbarModule, MatSidenavModule, MatListModule, MatIconModule, MatButtonModule],
  template: `
    <mat-toolbar color="primary">
      @if (isCompact) {
        <button mat-icon-button aria-label="Toggle navigation" [attr.aria-expanded]="menuOpen" (click)="toggleMenu()">
          <mat-icon>menu</mat-icon>
        </button>
      }
      <span>DirectPrintCloud</span>
      @if (auth.organizationRole(); as role) { <span class="role">{{ role }}</span> }
      <span class="spacer"></span>
      <button mat-button [disabled]="loggingOut" (click)="logout()">{{ loggingOut ? 'Signing out...' : 'Logout' }}</button>
    </mat-toolbar>
    @if (logoutError) { <p class="logout-error" role="alert">{{ logoutError }}</p> }
    <mat-sidenav-container>
      <mat-sidenav [mode]="isCompact ? 'over' : 'side'" [opened]="!isCompact || menuOpen" (closedStart)="menuOpen = false">
        <mat-nav-list>
          <a mat-list-item routerLink="/" routerLinkActive="active" [routerLinkActiveOptions]="{exact:true}" (click)="closeMenu()">Dashboard</a>
          <a mat-list-item routerLink="/printers" routerLinkActive="active" (click)="closeMenu()">Printers</a>
          @if (auth.canManageOrganization()) {
            <a mat-list-item routerLink="/agents" routerLinkActive="active" (click)="closeMenu()">Agents</a>
          }
          <a mat-list-item routerLink="/jobs" routerLinkActive="active" (click)="closeMenu()">Print Jobs</a>
          <a mat-list-item routerLink="/documents" routerLinkActive="active" (click)="closeMenu()">Documents</a>
          <a mat-list-item routerLink="/users" routerLinkActive="active" (click)="closeMenu()">Users &amp; Memberships</a>
          <a mat-list-item routerLink="/organization" routerLinkActive="active" (click)="closeMenu()">Organization</a>
        </mat-nav-list>
      </mat-sidenav>
      <mat-sidenav-content><main class="content"><router-outlet /></main></mat-sidenav-content>
    </mat-sidenav-container>
  `,
  styles: [`.spacer{flex:1}.role{margin-left:16px;font-size:.8rem;opacity:.85}.active{background:#e3f2fd}.logout-error{padding:0 24px;color:#b00020}mat-sidenav-container{min-height:calc(100vh - 64px)}mat-sidenav{width:min(280px,80vw)}.content{padding:clamp(12px,3vw,24px)}@media(max-width:760px){mat-sidenav-container{min-height:calc(100vh - 56px)}}`]
})
export class AppShellComponent implements OnInit {
  loggingOut = false;
  logoutError: string | null = null;
  isCompact = false;
  menuOpen = true;

  constructor(
    readonly auth: AuthService,
    private breakpoints: BreakpointObserver,
    private destroyRef: DestroyRef
  ) {}

  ngOnInit(): void {
    this.breakpoints.observe('(max-width: 760px)')
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe(({ matches }) => {
        this.isCompact = matches;
        this.menuOpen = !matches;
      });
  }

  toggleMenu(): void {
    this.menuOpen = !this.menuOpen;
  }

  closeMenu(): void {
    if (this.isCompact) this.menuOpen = false;
  }

  logout(): void {
    if (this.loggingOut) return;
    this.loggingOut = true;
    this.logoutError = null;
    this.auth.logout().pipe(finalize(() => this.loggingOut = false)).subscribe({
      error: error => this.logoutError = apiErrorMessage(error, 'Logout could not be confirmed by the server. Your session may remain active; please try again.')
    });
  }
}
