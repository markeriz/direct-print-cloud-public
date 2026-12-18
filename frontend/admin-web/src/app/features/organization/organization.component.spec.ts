import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService } from '../../core/auth.service';
import { OrganizationComponent } from './organization.component';

describe('OrganizationComponent', () => {
  let http: HttpTestingController;
  let auth: AuthService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [OrganizationComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])]
    });
    http = TestBed.inject(HttpTestingController);
    auth = TestBed.inject(AuthService);
    auth.authenticated.set(true);
    auth.organizationId.set('organization-id');
  });

  afterEach(() => http.verify());

  it('shows inactive status and updates organization name for an Admin', () => {
    auth.organizationRole.set('Admin');
    const fixture = TestBed.createComponent(OrganizationComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/organizations/current').flush({
      id: 'organization-id',
      name: 'Old name',
      slug: 'old-name',
      isActive: false
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Inactive');
    expect(fixture.nativeElement.textContent).toContain('This organization is inactive');

    const component = fixture.componentInstance;
    component.form.controls.name.setValue('New name');
    component.save();
    http.expectOne(request => request.url === '/api/v1/organizations/current' && request.method === 'PATCH')
      .flush({ id: 'organization-id', name: 'New name', slug: 'old-name', isActive: false });

    expect(component.organization?.name).toBe('New name');
    expect(component.success).toBe('Organization name updated.');
  });

  it('does not render a write form for a User role', () => {
    auth.organizationRole.set('User');
    const fixture = TestBed.createComponent(OrganizationComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/organizations/current').flush({
      id: 'organization-id',
      name: 'Organization',
      slug: 'organization',
      isActive: true
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('form')).toBeNull();
    expect(fixture.nativeElement.textContent).toContain('read-only for your role');
    http.expectNone(request => request.method === 'PATCH');
  });
});
