import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { JobsComponent } from './jobs.component';

describe('JobsComponent', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [JobsComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()]
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('shows exact Backend job states and loads the supported event history', () => {
    const fixture = TestBed.createComponent(JobsComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/print-jobs?page=1&pageSize=100').flush([{
      id: 'job-id',
      organizationId: 'organization-id',
      documentId: 'document-id',
      printerId: 'printer-id',
      status: 'SubmittedToSpooler',
      copies: 1,
      attemptCount: 1,
      createdAtUtc: '2026-12-18T10:00:00Z',
      expiresAtUtc: '2026-12-18T11:00:00Z'
    }, {
      id: 'unknown-job',
      organizationId: 'organization-id',
      documentId: 'document-id',
      printerId: 'printer-id',
      status: 'Unknown',
      copies: 1,
      attemptCount: 1,
      createdAtUtc: '2026-12-18T10:00:00Z',
      expiresAtUtc: '2026-12-18T11:00:00Z'
    }]);
    http.expectOne('/api/v1/documents?page=1&pageSize=100').flush([]);
    http.expectOne('/api/v1/printers?page=1&pageSize=100').flush([]);

    const component = fixture.componentInstance;
    expect(component.statusLabel('SubmittedToSpooler')).toContain('physical output is not confirmed');
    expect(component.statusLabel('SpoolerCompleted')).toContain('not independently verified');
    expect(component.statusLabel('Unknown')).toContain('do not retry automatically');

    component.toggleEvents(component.jobs[0]);
    http.expectOne('/api/v1/print-jobs/job-id/events').flush([{
      id: 'event-id',
      previousStatus: 'Submitting',
      newStatus: 'SubmittedToSpooler',
      eventType: 'StatusChanged',
      actorType: 'Agent',
      correlationId: 'correlation-id',
      createdAtUtc: '2026-12-18T10:01:00Z'
    }]);
    expect(component.events.map(event => event.newStatus)).toEqual(['SubmittedToSpooler']);
    http.expectNone(request => request.method === 'POST' || request.method === 'DELETE');
  });
});
