import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { BreakpointObserver } from '@angular/cdk/layout';
import { provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { AuthService } from '../core/auth.service';
import { AppShellComponent } from './app-shell.component';

describe('AppShellComponent authorization navigation', () => {
  const role = signal<'Owner' | 'Admin' | 'User' | null>(null);
  const auth = {
    organizationRole: role,
    canManageOrganization: () => role() === 'Owner' || role() === 'Admin',
    logout: () => of(undefined)
  };

  beforeEach(() => {
    role.set(null);
    TestBed.configureTestingModule({
      imports: [AppShellComponent],
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: auth },
        { provide: BreakpointObserver, useValue: { observe: () => of({ matches: false }) } }
      ]
    });
  });

  it('does not expose admin-only navigation before role initialization', () => {
    const fixture = TestBed.createComponent(AppShellComponent);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('a[href="/agents"]')).toBeNull();
    expect(fixture.nativeElement.querySelector('a[href="/audit"]')).toBeNull();
  });

  it('renders role-aware navigation after authorization is resolved', () => {
    role.set('User');
    const fixture = TestBed.createComponent(AppShellComponent);
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('a[href="/agents"]')).toBeNull();
    expect(fixture.nativeElement.querySelector('a[href="/users"]')).not.toBeNull();

    role.set('Admin');
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('a[href="/agents"]')).not.toBeNull();
  });
});
