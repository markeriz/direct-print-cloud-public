import { Component, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { MatCardModule } from '@angular/material/card';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { forkJoin, of } from 'rxjs';
import { catchError } from 'rxjs/operators';
import { ApiService } from '../../core/api.service';

@Component({
  standalone: true,
  imports: [CommonModule, MatCardModule, MatProgressBarModule],
  template: `
    <h1>Dashboard</h1>
    <mat-progress-bar *ngIf="loading" mode="indeterminate"></mat-progress-bar>
    <section class="cards">
      <mat-card><h2>{{ printers?.length ?? 'Unavailable' }}</h2><p>Printers</p></mat-card>
      <mat-card><h2>{{ agents?.length ?? 'Unavailable' }}</h2><p>Agents</p></mat-card>
      <mat-card><h2>{{ jobs?.length ?? 'Unavailable' }}</h2><p>Print jobs</p></mat-card>
      <mat-card><h2>{{ documents?.length ?? 'Unavailable' }}</h2><p>Documents</p></mat-card>
    </section>
    <p *ngIf="error" class="error">{{ error }}</p>
  `,
  styles: [`.cards{display:grid;grid-template-columns:repeat(auto-fit,minmax(180px,1fr));gap:16px}.error{color:#b00020}`]
})
export class DashboardComponent implements OnInit {
  printers: unknown[] | null = null;
  agents: unknown[] | null = null;
  jobs: unknown[] | null = null;
  documents: unknown[] | null = null;
  loading = true;
  error = '';

  constructor(private api: ApiService) {}

  ngOnInit() {
    forkJoin({
      printers: this.api.printers('').pipe(catchError(() => of(null))),
      agents: this.api.agents('').pipe(catchError(() => of(null))),
      jobs: this.api.jobs('').pipe(catchError(() => of(null))),
      documents: this.api.documents('').pipe(catchError(() => of(null)))
    }).subscribe({
      next: result => {
        this.printers = result.printers as unknown[] | null;
        this.agents = result.agents as unknown[] | null;
        this.jobs = result.jobs as unknown[] | null;
        this.documents = result.documents as unknown[] | null;
        this.loading = false;
        if ([result.printers, result.agents, result.jobs, result.documents].some(value => value === null)) this.error = 'Some dashboard data was unavailable.';
      },
      error: () => { this.error = 'Dashboard data could not be loaded.'; this.loading = false; }
    });
  }
}
