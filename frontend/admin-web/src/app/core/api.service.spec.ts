import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ApiService } from './api.service';

describe('ApiService Backend compatibility', () => {
  let api: ApiService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()]
    });
    api = TestBed.inject(ApiService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('uses the same-origin API path and the Backend pagination contract', () => {
    expect(api.baseUrl).toBe('/api/v1');
    let completed = false;
    api.printers(2, 50).subscribe(() => completed = true);
    const request = http.expectOne('/api/v1/printers?page=2&pageSize=50');
    expect(request.request.method).toBe('GET');
    expect(request.request.withCredentials).toBe(true);
    request.flush([]);
    expect(completed).toBe(true);
  });

  it('uses the existing member creation contract without inventing invitations', () => {
    let memberId = '';
    api.addMember({ email: 'existing@example.test', role: 'User' }).subscribe(member => memberId = member.id);
    const request = http.expectOne('/api/v1/organizations/current/members');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ email: 'existing@example.test', role: 'User' });
    request.flush({
      id: 'membership-id',
      userId: 'user-id',
      email: 'existing@example.test',
      displayName: 'Existing User',
      role: 'User',
      isActive: true
    });
    expect(memberId).toBe('membership-id');
  });

  it('submits a PDF as multipart form data and does not set a fabricated content type', () => {
    const file = new File(['%PDF-1.7'], 'document.pdf', { type: 'application/pdf' });
    api.uploadDocument(file).subscribe();
    const request = http.expectOne('/api/v1/documents');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toBeInstanceOf(FormData);
    expect((request.request.body as FormData).get('file')).toMatchObject({
      name: 'document.pdf',
      type: 'application/pdf',
      size: file.size
    });
    expect(request.request.headers.has('Content-Type')).toBe(false);
    request.flush({
      id: 'document-id',
      originalFileName: 'document.pdf',
      contentType: 'application/pdf',
      fileSizeBytes: file.size,
      pageCount: 1,
      scanStatus: 'Accepted',
      createdAtUtc: '2026-12-18T10:00:00Z'
    });
  });

  it('uses the supported job-events read endpoint', () => {
    let count = 0;
    api.jobEvents('job-id').subscribe(events => count = events.length);
    const request = http.expectOne('/api/v1/print-jobs/job-id/events');
    expect(request.request.method).toBe('GET');
    request.flush([]);
    expect(count).toBe(0);
  });
});
