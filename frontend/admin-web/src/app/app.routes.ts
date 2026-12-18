import { Routes } from '@angular/router';
import { adminGuard, authGuard } from './core/auth.guard';
import { AccessStateComponent } from './features/access-state/access-state.component';

export const routes: Routes = [
  { path: 'login', loadComponent: () => import('./features/auth/login-page.component').then(m => m.LoginPageComponent) },
  { path: 'forbidden', component: AccessStateComponent, data: { title: 'Access denied', message: 'Your current organization membership may be inactive or inaccessible, or your role may not allow this page. Sign in again or contact an organization administrator.' } },
  { path: 'session-unavailable', component: AccessStateComponent, data: { title: 'Session unavailable', message: 'The service could not verify your session and organization permissions. Try again when the service is available.' } },
  {
    path: '',
    canActivateChild: [authGuard],
    loadComponent: () => import('./shell/app-shell.component').then(m => m.AppShellComponent),
    children: [
      { path: '', loadComponent: () => import('./features/dashboard/dashboard.component').then(m => m.DashboardComponent) },
      { path: 'printers', loadComponent: () => import('./features/printers/printers.component').then(m => m.PrintersComponent) },
      { path: 'agents', canActivate: [adminGuard], loadComponent: () => import('./features/agents/agents.component').then(m => m.AgentsComponent) },
      { path: 'jobs', loadComponent: () => import('./features/jobs/jobs.component').then(m => m.JobsComponent) },
      { path: 'documents', loadComponent: () => import('./features/documents/documents.component').then(m => m.DocumentsComponent) },
      { path: 'users', loadComponent: () => import('./features/users/users.component').then(m => m.UsersComponent) },
      { path: 'organization', loadComponent: () => import('./features/organization/organization.component').then(m => m.OrganizationComponent) },
      { path: 'audit', component: AccessStateComponent, data: { title: 'Audit logs unavailable', message: 'The Backend does not currently provide a safe audit-listing endpoint.' } }
    ]
  },
  { path: '**', redirectTo: '' }
];
