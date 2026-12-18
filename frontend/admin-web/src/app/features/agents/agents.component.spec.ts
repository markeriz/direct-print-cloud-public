import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { AgentsComponent } from './agents.component';

describe('AgentsComponent', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [AgentsComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()]
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.restoreAllMocks();
  });

  it('creates one enrollment code and keeps the returned secret only in component state', () => {
    const fixture = TestBed.createComponent(AgentsComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/agents?page=1&pageSize=100').flush([]);

    const component = fixture.componentInstance;
    component.createEnrollmentCode();
    component.createEnrollmentCode();
    const requests = http.match(request => request.url === '/api/v1/agents/enrollment-codes');
    expect(requests).toHaveLength(1);
    expect(requests[0].request.method).toBe('POST');
    expect(requests[0].request.body).toBeNull();
    requests[0].flush({ code: 'one-time-code', expiresAtUtc: '2026-12-18T10:15:00Z' });

    expect(component.oneTimeSecret).toBe('one-time-code');
    expect(component.secretExpiresAt).toBe('2026-12-18T10:15:00Z');
    expect(component.success).toContain('Enrollment code created');
    component.clearSecret();
    expect(component.oneTimeSecret).toBeNull();
  });

  it('shows an explicit permission error and does not store a secret after rejection', () => {
    const fixture = TestBed.createComponent(AgentsComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/agents?page=1&pageSize=100').flush([]);

    fixture.componentInstance.createEnrollmentCode();
    http.expectOne('/api/v1/agents/enrollment-codes').flush(
      { detail: 'Agent management is not allowed.' },
      { status: 403, statusText: 'Forbidden' }
    );

    expect(fixture.componentInstance.error).toContain('permission');
    expect(fixture.componentInstance.oneTimeSecret).toBeNull();
  });

  it('refreshes Agent status after credential rotation and blocks reapproval of revoked Agents', () => {
    const fixture = TestBed.createComponent(AgentsComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/agents?page=1&pageSize=100').flush([{
      id: 'agent-id',
      name: 'Office Agent',
      machineIdentifier: 'machine-01',
      isActive: true,
      approvalStatus: 'AppApproved',
      credentialVersion: 1
    }]);
    vi.spyOn(window, 'confirm').mockReturnValue(true);

    const component = fixture.componentInstance;
    component.rotateCredential(component.agents[0]);
    http.expectOne('/api/v1/agents/agent-id/rotate-credentials').flush({
      agentId: 'agent-id',
      credential: 'replacement-credential'
    });
    http.expectOne('/api/v1/agents/agent-id').flush({
      id: 'agent-id',
      name: 'Office Agent',
      machineIdentifier: 'machine-01',
      isActive: true,
      approvalStatus: 'AppApproved',
      credentialVersion: 2
    });

    expect(component.oneTimeSecret).toBe('replacement-credential');
    expect(component.agents[0].credentialVersion).toBe(2);
    component.approve({ ...component.agents[0], isActive: false, approvalStatus: 'Revoked' });
    http.expectNone('/api/v1/agents/agent-id/approve');
  });
});
