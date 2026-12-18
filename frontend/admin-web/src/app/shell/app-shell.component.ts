import { Component } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { MatToolbarModule } from '@angular/material/toolbar';
import { MatSidenavModule } from '@angular/material/sidenav';
import { MatListModule } from '@angular/material/list';
import { MatIconModule } from '@angular/material/icon';
import { MatButtonModule } from '@angular/material/button';
import { finalize } from 'rxjs';
import { AuthService } from '../core/auth.service';

@Component({
  standalone: true,
  imports: [RouterOutlet, RouterLink, RouterLinkActive, MatToolbarModule, MatSidenavModule, MatListModule, MatIconModule, MatButtonModule],
  template: `
    <mat-toolbar color="primary"><span>DirectPrintCloud</span><span class="spacer"></span><button mat-button [disabled]="loggingOut" (click)="logout()">Logout</button></mat-toolbar>
    @if (logoutError) { <p class="logout-error" role="alert">{{ logoutError }}</p> }
    <mat-sidenav-container>
      <mat-sidenav mode="side" opened>
        <mat-nav-list>
          <a mat-list-item routerLink="/" routerLinkActive="active" [routerLinkActiveOptions]="{exact:true}">Dashboard</a>
          <a mat-list-item routerLink="/printers" routerLinkActive="active">Printers</a>
          <a mat-list-item routerLink="/agents" routerLinkActive="active">Agents</a>
          <a mat-list-item routerLink="/jobs" routerLinkActive="active">Print Jobs</a>
          <a mat-list-item routerLink="/documents" routerLinkActive="active">Documents</a>
          <a mat-list-item routerLink="/users" routerLinkActive="active">Users</a>
          <a mat-list-item routerLink="/organization" routerLinkActive="active">Organization</a>
          <a mat-list-item routerLink="/audit" routerLinkActive="active">Audit Logs</a>
        </mat-nav-list>
      </mat-sidenav>
      <mat-sidenav-content><main class="content"><router-outlet /></main></mat-sidenav-content>
    </mat-sidenav-container>
  `,
  styles: [`.spacer{flex:1}.active{background:#e3f2fd}.logout-error{padding:0 24px;color:#b00020}mat-sidenav-container{height:calc(100vh - 64px)}mat-sidenav{width:230px}.content{padding:24px}`]
})
export class AppShellComponent {
  loggingOut = false;
  logoutError: string | null = null;

  constructor(readonly auth: AuthService) {}

  logout(): void {
    if (this.loggingOut) return;
    this.loggingOut = true;
    this.logoutError = null;
    this.auth.logout().pipe(finalize(() => this.loggingOut = false)).subscribe({
      error: () => this.logoutError = 'Logout could not be confirmed by the server. Your session may remain active; please try again.'
    });
  }
}
