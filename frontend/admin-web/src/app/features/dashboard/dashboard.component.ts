import { CommonModule } from '@angular/common';
import { Component, OnInit } from '@angular/core';
import { MatCardModule } from '@angular/material/card';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { forkJoin, of } from 'rxjs';
import { catchError } from 'rxjs/operators';
import { ApiService } from '../../core/api.service';
import { apiErrorMessage } from '../../core/api-error';
import { AuthService } from '../../core/auth.service';
import { AgentResponse, DocumentResponse, PrintJobResponse, PrinterResponse } from '../../core/models';

type AgentMetric = AgentResponse[] | 'restricted' | null;

@Component({
  standalone: true,
  imports: [CommonModule, MatCardModule, MatProgressBarModule],
  template: `
    <h1>Dashboard</h1>
    <mat-progress-bar *ngIf="loading" mode="indeterminate"></mat-progress-bar>
    <section class="cards">
      <mat-card><h2>{{ printers?.length ?? 'Unavailable' }}</h2><p>Printers</p><p *ngIf="errors.printers" class="error">{{ errors.printers }}</p></mat-card>
      <mat-card><h2>{{ agentCount() }}</h2><p>Agents</p><p *ngIf="errors.agents" class="error">{{ errors.agents }}</p></mat-card>
      <mat-card><h2>{{ jobs?.length ?? 'Unavailable' }}</h2><p>Print jobs</p><p *ngIf="errors.jobs" class="error">{{ errors.jobs }}</p></mat-card>
      <mat-card><h2>{{ documents?.length ?? 'Unavailable' }}</h2><p>Documents</p><p *ngIf="errors.documents" class="error">{{ errors.documents }}</p></mat-card>
    </section>
    <p class="hint">Counts reflect the first page (up to 100 records) returned by the Backend.</p>
    <p *ngIf="!loading && !printers?.length && !jobs?.length && !documents?.length" role="status">No printable resources or jobs were returned for this organization.</p>
  `,
  styles: [`.cards{display:grid;grid-template-columns:repeat(auto-fit,minmax(180px,1fr));gap:16px}.error{color:#b00020}.hint{color:#555}`]
})
export class DashboardComponent implements OnInit {
  printers: PrinterResponse[] | null = null;
  agents: AgentMetric = null;
  jobs: PrintJobResponse[] | null = null;
  documents: DocumentResponse[] | null = null;
  loading = false;
  errors = { printers: '', agents: '', jobs: '', documents: '' };

  constructor(private api: ApiService, private auth: AuthService) {}

  ngOnInit(): void {
    this.loading = true;
    forkJoin({
      printers: this.api.printers().pipe(catchError(error => {
        this.errors.printers = apiErrorMessage(error, 'Printer data unavailable.');
        return of(null);
      })),
      agents: this.auth.canManageOrganization()
        ? this.api.agents().pipe(catchError(error => {
          this.errors.agents = apiErrorMessage(error, 'Agent data unavailable.');
          return of(null);
        }))
        : of('restricted' as const),
      jobs: this.api.jobs().pipe(catchError(error => {
        this.errors.jobs = apiErrorMessage(error, 'Print-job data unavailable.');
        return of(null);
      })),
      documents: this.api.documents().pipe(catchError(error => {
        this.errors.documents = apiErrorMessage(error, 'Document data unavailable.');
        return of(null);
      }))
    }).subscribe(result => {
      this.printers = result.printers;
      this.agents = result.agents;
      this.jobs = result.jobs;
      this.documents = result.documents;
      this.loading = false;
    });
  }

  agentCount(): number | string {
    if (this.agents === 'restricted') return 'Restricted';
    return this.agents?.length ?? 'Unavailable';
  }
}
