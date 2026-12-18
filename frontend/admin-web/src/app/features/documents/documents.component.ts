import { CommonModule, DatePipe } from '@angular/common';
import { Component, OnInit } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { ApiService } from '../../core/api.service';
import { apiErrorMessage } from '../../core/api-error';
import { DocumentResponse } from '../../core/models';

@Component({
  standalone: true,
  imports: [CommonModule, DatePipe, MatButtonModule, MatCardModule, MatProgressBarModule],
  template: `
    <mat-card>
      <h1>Documents</h1>
      <section class="upload">
        <label for="document-file">Upload PDF (maximum 25 MiB)</label>
        <input #fileInput id="document-file" type="file" accept=".pdf,application/pdf" (change)="selectFile($event)">
        <button mat-raised-button color="primary" type="button" [disabled]="!selectedFile || savingDocumentId !== null" (click)="upload(fileInput)">
          {{ savingDocumentId === 'upload' ? 'Uploading...' : 'Upload' }}
        </button>
      </section>
      <p class="hint">The Backend validates PDF content and scan status. The file input filter is only a convenience, not validation.</p>
      <mat-progress-bar *ngIf="loading" mode="indeterminate"></mat-progress-bar>
      <p *ngIf="!loading && documents.length === 0" role="status">No documents are available for this organization.</p>
      <div class="table-wrap" *ngIf="documents.length">
        <table>
          <thead><tr><th>File</th><th>Content type</th><th>Size</th><th>Pages</th><th>Validation status</th><th>Uploaded</th><th>Actions</th></tr></thead>
          <tbody>
            @for (document of documents; track document.id) {
              <tr>
                <td>{{ document.originalFileName }}</td>
                <td>{{ document.contentType }}</td>
                <td>{{ formatBytes(document.fileSizeBytes) }}</td>
                <td>{{ document.pageCount ?? 'Unavailable' }}</td>
                <td>{{ scanStatus(document.scanStatus) }}</td>
                <td>{{ document.createdAtUtc | date:'medium' }}</td>
                <td><button mat-button type="button" [disabled]="savingDocumentId !== null" (click)="delete(document)">
                  {{ savingDocumentId === document.id ? 'Deleting...' : 'Delete' }}
                </button></td>
              </tr>
            }
          </tbody>
        </table>
      </div>
      <button *ngIf="hasMore && !loading" mat-button type="button" (click)="loadMore()">Load more</button>
      @if (success) { <p class="success" role="status">{{ success }}</p> }
      @if (error) { <p class="error" role="alert">{{ error }}</p> }
    </mat-card>
  `,
  styles: [`
    .upload{display:flex;align-items:center;gap:12px;flex-wrap:wrap;margin:16px 0}
    .table-wrap{overflow-x:auto}table{width:100%;border-collapse:collapse}
    th,td{text-align:left;padding:10px;border-bottom:1px solid #ddd;white-space:nowrap}
    .hint{color:#555}.error{color:#b00020}.success{color:#176b35}
    @media(max-width:600px){.upload>*{flex:1 1 100%}}
  `]
})
export class DocumentsComponent implements OnInit {
  documents: DocumentResponse[] = [];
  loading = false;
  hasMore = false;
  savingDocumentId: string | null = null;
  selectedFile: File | null = null;
  error = '';
  success = '';
  private page = 1;

  constructor(private api: ApiService) {}

  ngOnInit(): void {
    this.loadDocuments();
  }

  loadMore(): void {
    if (this.loading || !this.hasMore) return;
    this.loadDocuments(true);
  }

  selectFile(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0] ?? null;
    this.error = '';
    this.success = '';
    if (!file) {
      this.selectedFile = null;
      return;
    }
    if (!file.name.toLowerCase().endsWith('.pdf')) {
      this.selectedFile = null;
      this.error = 'Select a PDF file.';
      input.value = '';
      return;
    }
    if (file.size === 0 || file.size > 25 * 1024 * 1024) {
      this.selectedFile = null;
      this.error = 'The PDF must be between 1 byte and 25 MiB.';
      input.value = '';
      return;
    }
    this.selectedFile = file;
  }

  upload(input: HTMLInputElement): void {
    if (!this.selectedFile || this.savingDocumentId !== null) return;
    this.savingDocumentId = 'upload';
    this.error = '';
    this.success = '';
    this.api.uploadDocument(this.selectedFile).subscribe({
      next: document => {
        this.documents = [document, ...this.documents];
        this.selectedFile = null;
        input.value = '';
        this.success = 'Document uploaded and accepted by the Backend validation pipeline.';
        this.savingDocumentId = null;
      },
      error: error => {
        this.error = apiErrorMessage(error, 'Document upload failed.');
        this.savingDocumentId = null;
      }
    });
  }

  delete(document: DocumentResponse): void {
    if (this.savingDocumentId !== null) return;
    if (!window.confirm(`Delete ${document.originalFileName}? This cannot be undone.`)) return;
    this.savingDocumentId = document.id;
    this.error = '';
    this.success = '';
    this.api.deleteDocument(document.id).subscribe({
      next: () => {
        this.documents = this.documents.filter(item => item.id !== document.id);
        this.success = 'Document deleted.';
        this.savingDocumentId = null;
      },
      error: error => {
        this.error = apiErrorMessage(error, 'Document could not be deleted. It may still be referenced by an active print job.');
        this.savingDocumentId = null;
      }
    });
  }

  scanStatus(status: string): string {
    switch (status) {
      case 'Accepted': return 'Accepted';
      case 'Pending': return 'Pending validation';
      case 'Rejected': return 'Rejected';
      case 'Failed': return 'Validation failed';
      default: return 'Unknown status';
    }
  }

  formatBytes(bytes: number): string {
    return bytes < 1024 * 1024
      ? `${Math.round(bytes / 1024)} KiB`
      : `${(bytes / (1024 * 1024)).toFixed(1)} MiB`;
  }

  private loadDocuments(append = false): void {
    if (this.loading) return;
    const requestedPage = append ? this.page + 1 : 1;
    this.loading = true;
    this.error = '';
    this.api.documents(requestedPage).subscribe({
      next: rows => {
        this.documents = append ? [...this.documents, ...rows] : rows;
        this.page = requestedPage;
        this.hasMore = rows.length === 100;
        this.loading = false;
      },
      error: error => {
        this.error = apiErrorMessage(error, 'Documents could not be loaded.');
        this.loading = false;
      }
    });
  }
}
