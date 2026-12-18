import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { vi } from 'vitest';
import { DocumentsComponent } from './documents.component';

describe('DocumentsComponent', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [DocumentsComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()]
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('rejects a non-PDF selection before making an upload request', () => {
    const fixture = TestBed.createComponent(DocumentsComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/documents?page=1&pageSize=100').flush([]);

    const input = document.createElement('input');
    input.type = 'file';
    Object.defineProperty(input, 'files', { value: [new File(['text'], 'notes.txt', { type: 'text/plain' })] });
    fixture.componentInstance.selectFile({ target: input } as unknown as Event);

    expect(fixture.componentInstance.error).toBe('Select a PDF file.');
    expect(fixture.componentInstance.selectedFile).toBeNull();
    http.expectNone(request => request.method === 'POST');
  });

  it('prevents duplicate uploads and records only the successful Backend response', () => {
    const fixture = TestBed.createComponent(DocumentsComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/documents?page=1&pageSize=100').flush([]);

    const component = fixture.componentInstance;
    const file = new File(['%PDF-1.7'], 'report.pdf', { type: 'application/pdf' });
    component.selectedFile = file;
    const input = document.createElement('input');
    input.type = 'file';
    component.upload(input);
    component.upload(input);

    const requests = http.match(request => request.url === '/api/v1/documents' && request.method === 'POST');
    expect(requests).toHaveLength(1);
    requests[0].flush({
      id: 'document-id',
      originalFileName: 'report.pdf',
      contentType: 'application/pdf',
      fileSizeBytes: file.size,
      pageCount: 1,
      scanStatus: 'Accepted',
      createdAtUtc: '2026-12-18T10:00:00Z'
    });

    expect(component.documents.map(item => item.id)).toEqual(['document-id']);
    expect(component.selectedFile).toBeNull();
    expect(component.success).toContain('Backend validation pipeline');
    expect(component.savingDocumentId).toBeNull();
  });

  it('preserves the document and shows a conflict when an active job prevents deletion', () => {
    const fixture = TestBed.createComponent(DocumentsComponent);
    fixture.detectChanges();
    http.expectOne('/api/v1/documents?page=1&pageSize=100').flush([{
      id: 'document-id',
      originalFileName: 'report.pdf',
      contentType: 'application/pdf',
      fileSizeBytes: 9,
      pageCount: 1,
      scanStatus: 'Accepted',
      createdAtUtc: '2026-12-18T10:00:00Z'
    }]);

    vi.spyOn(window, 'confirm').mockReturnValue(true);
    const component = fixture.componentInstance;
    component.delete(component.documents[0]);
    http.expectOne(request => request.url === '/api/v1/documents/document-id' && request.method === 'DELETE')
      .flush({ detail: 'The document is referenced by an active job.' }, { status: 409, statusText: 'Conflict' });

    expect(component.documents).toHaveLength(1);
    expect(component.error).toBe('The document is referenced by an active job.');
    expect(component.success).toBe('');
  });
});
