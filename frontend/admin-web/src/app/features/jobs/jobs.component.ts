import { CommonModule, DatePipe } from '@angular/common';
import { Component, OnInit } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { ApiService } from '../../core/api.service';
import { apiErrorMessage } from '../../core/api-error';
import { DocumentResponse, PrintJobEventResponse, PrintJobResponse, PrinterResponse } from '../../core/models';

@Component({
  standalone: true,
  imports: [CommonModule, DatePipe, MatButtonModule, MatCardModule, MatProgressBarModule],
  template: `
    <mat-card>
      <h1>Print Jobs</h1>
      <mat-progress-bar *ngIf="loading" mode="indeterminate"></mat-progress-bar>
      <p *ngIf="!loading && jobs.length === 0" role="status">No print jobs were returned for this organization.</p>
      <div class="table-wrap" *ngIf="jobs.length">
        <table>
          <thead><tr><th>Job</th><th>Document</th><th>Printer</th><th>Status</th><th>Copies</th><th>Attempts</th><th>Created</th><th>Expires</th><th>History</th></tr></thead>
          <tbody>
            @for (job of jobs; track job.id) {
              <tr>
                <td><code>{{ job.id }}</code></td>
                <td>{{ documentName(job.documentId) }}</td>
                <td>{{ printerName(job.printerId) }}</td>
                <td>{{ statusLabel(job.status) }}</td>
                <td>{{ job.copies }}</td>
                <td>{{ job.attemptCount }}</td>
                <td>{{ job.createdAtUtc | date:'medium' }}</td>
                <td>{{ job.expiresAtUtc | date:'medium' }}</td>
                <td><button mat-button type="button" [disabled]="eventsLoading" (click)="toggleEvents(job)">
                  {{ selectedJobId === job.id ? 'Hide' : 'View' }} history
                </button></td>
              </tr>
              @if (selectedJobId === job.id) {
                <tr class="history-row">
                  <td colspan="9">
                    <h2>Status history for {{ job.id }}</h2>
                    <mat-progress-bar *ngIf="eventsLoading" mode="indeterminate"></mat-progress-bar>
                    <p *ngIf="eventsError" class="error" role="alert">{{ eventsError }}</p>
                    <p *ngIf="!eventsLoading && !eventsError && events.length === 0" role="status">No status events were returned.</p>
                    <ol>
                      @for (event of events; track event.id) {
                        <li>{{ event.createdAtUtc | date:'medium' }} — {{ statusLabel(event.newStatus) }} ({{ event.eventType }})</li>
                      }
                    </ol>
                  </td>
                </tr>
              }
            }
          </tbody>
        </table>
      </div>
      <button *ngIf="hasMore && !loading" mat-button type="button" (click)="loadMore()">Load more</button>
      <p class="hint">A Submitted to spooler state is not confirmation of physical output. Spooler reports completion is not independently verified paper output. An Unknown outcome must not be automatically retried.</p>
      @if (error) { <p class="error" role="alert">{{ error }}</p> }
    </mat-card>
  `,
  styles: [`
    .table-wrap{overflow-x:auto}table{width:100%;border-collapse:collapse}
    th,td{text-align:left;padding:10px;border-bottom:1px solid #ddd;vertical-align:top}
    code{overflow-wrap:anywhere}.history-row td{white-space:normal;background:#f7f9fb}
    .hint{color:#555}.error{color:#b00020}
  `]
})
export class JobsComponent implements OnInit {
  jobs: PrintJobResponse[] = [];
  documents: DocumentResponse[] = [];
  printers: PrinterResponse[] = [];
  events: PrintJobEventResponse[] = [];
  loading = false;
  eventsLoading = false;
  hasMore = false;
  selectedJobId: string | null = null;
  error = '';
  eventsError = '';
  private page = 1;

  constructor(private api: ApiService) {}

  ngOnInit(): void {
    this.loadJobs();
    this.loadReferences();
  }

  loadMore(): void {
    if (this.loading || !this.hasMore) return;
    this.loadJobs(true);
  }

  toggleEvents(job: PrintJobResponse): void {
    if (this.eventsLoading) return;
    if (this.selectedJobId === job.id) {
      this.selectedJobId = null;
      this.events = [];
      this.eventsError = '';
      return;
    }
    this.selectedJobId = job.id;
    this.events = [];
    this.eventsError = '';
    this.eventsLoading = true;
    this.api.jobEvents(job.id).subscribe({
      next: events => {
        this.events = events;
        this.eventsLoading = false;
      },
      error: error => {
        this.eventsError = apiErrorMessage(error, 'Job status history could not be loaded.');
        this.eventsLoading = false;
      }
    });
  }

  statusLabel(status: string): string {
    switch (status) {
      case 'Queued': return 'Queued';
      case 'Claimed': return 'Claimed by an Agent';
      case 'Downloading': return 'Downloading document';
      case 'Prepared': return 'Prepared for submission';
      case 'Submitting': return 'Submitting to printer spooler';
      case 'SubmittedToSpooler': return 'Submitted to spooler; physical output is not confirmed';
      case 'SpoolerCompleted': return 'Spooler reports completion; physical output is not independently verified';
      case 'Failed': return 'Failed';
      case 'Cancelled': return 'Cancelled by Backend';
      case 'Expired': return 'Expired';
      case 'Unknown': return 'Outcome unknown; do not retry automatically';
      default: return 'Unrecognized Backend status';
    }
  }

  documentName(documentId: string): string {
    return this.documents.find(document => document.id === documentId)?.originalFileName ?? documentId;
  }

  printerName(printerId: string): string {
    return this.printers.find(printer => printer.id === printerId)?.name ?? printerId;
  }

  private loadJobs(append = false): void {
    if (this.loading) return;
    const requestedPage = append ? this.page + 1 : 1;
    this.loading = true;
    this.error = '';
    this.api.jobs(requestedPage).subscribe({
      next: rows => {
        this.jobs = append ? [...this.jobs, ...rows] : rows;
        this.page = requestedPage;
        this.hasMore = rows.length === 100;
        this.loading = false;
      },
      error: error => {
        this.error = apiErrorMessage(error, 'Print jobs could not be loaded.');
        this.loading = false;
      }
    });
  }

  private loadReferences(): void {
    this.api.documents().subscribe({
      next: documents => this.documents = documents,
      error: error => this.error = apiErrorMessage(error, 'Document names could not be loaded.')
    });
    this.api.printers().subscribe({
      next: printers => this.printers = printers,
      error: error => this.error = apiErrorMessage(error, 'Printer names could not be loaded.')
    });
  }
}
