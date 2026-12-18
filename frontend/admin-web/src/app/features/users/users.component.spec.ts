import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { UsersComponent } from './users.component';

describe('UsersComponent', () => {
  let http: HttpTestingController;
  let auth: AuthService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [UsersComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([{ path: 'login', children: [] }])]
    });
    http = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
    auth.authenticated.set(true);
    auth.userId.set('current-user');
    auth.organizationId.set('organization-id');
  });

  afterEach(() => http.verify());

  it('prevents duplicate member submissions and updates the list after success', () => {
    auth.organizationRole.set('Admin');
    const fixture = TestBed.createComponent(UsersComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/organizations/current/members?page=1&pageSize=100').flush([]);

    const component = fixture.componentInstance;
    expect(component.addableRoles).toEqual(['Admin', 'User']);
    component.addForm.setValue({ email: 'new@example.test', role: 'User' });
    component.addMember();
    component.addMember();
    const requests = http.match('/api/v1/organizations/current/members');
    expect(requests).toHaveLength(1);
    expect(requests[0].request.body).toEqual({ email: 'new@example.test', role: 'User' });
    requests[0].flush({
      id: 'new-membership',
      userId: 'new-user',
      email: 'new@example.test',
      displayName: 'New User',
      role: 'User',
      isActive: true
    });

    expect(component.memberships.map(member => member.id)).toEqual(['new-membership']);
    expect(component.success).toBe('Member added.');
    expect(component.savingId).toBeNull();
  });

  it('hides and rejects write actions for a User role', () => {
    auth.organizationRole.set('User');
    const fixture = TestBed.createComponent(UsersComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/organizations/current/members?page=1&pageSize=100').flush([{
      id: 'membership-id',
      userId: 'other-user',
      email: 'other@example.test',
      displayName: 'Other User',
      role: 'User',
      isActive: true
    }]);
    fixture.detectChanges();

    expect(fixture.nativeElement.querySelector('.add-form')).toBeNull();
    expect(fixture.nativeElement.textContent).not.toContain('Deactivate');
    fixture.componentInstance.addForm.setValue({ email: 'new@example.test', role: 'User' });
    fixture.componentInstance.addMember();
    http.expectNone(request => request.method === 'POST');
  });

  it('surfaces Backend membership conflicts without clearing the form as a success', () => {
    auth.organizationRole.set('Owner');
    const fixture = TestBed.createComponent(UsersComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/organizations/current/members?page=1&pageSize=100').flush([]);

    const component = fixture.componentInstance;
    component.addForm.setValue({ email: 'existing@example.test', role: 'Admin' });
    component.addMember();
    http.expectOne(request => request.method === 'POST').flush(
      { detail: 'User is already a member.' },
      { status: 409, statusText: 'Conflict' }
    );

    expect(component.error).toBe('User is already a member.');
    expect(component.success).toBe('');
    expect(component.addForm.controls.email.value).toBe('existing@example.test');
  });

  it('clears the current session after Backend deactivates the current membership', () => {
    auth.organizationRole.set('Owner');
    const fixture = TestBed.createComponent(UsersComponent);
    fixture.detectChanges();
    const membership = {
      id: 'current-membership',
      userId: 'current-user',
      email: 'current@example.test',
      displayName: 'Current User',
      role: 'Owner' as const,
      isActive: true
    };
    http.expectOne('/api/v1/organizations/current/members?page=1&pageSize=100').flush([membership]);
    vi.spyOn(window, 'confirm').mockReturnValue(true);

    fixture.componentInstance.deactivate(membership);
    http.expectOne(request => request.method === 'DELETE' && request.url.endsWith('/current-membership'))
      .flush(null, { status: 204, statusText: 'No Content' });

    expect(auth.authenticated()).toBe(false);
    expect(auth.userId()).toBeNull();
  });
});
