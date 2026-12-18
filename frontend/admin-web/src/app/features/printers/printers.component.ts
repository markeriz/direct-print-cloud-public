import { Component, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { MatTableModule } from '@angular/material/table';
import { MatCardModule } from '@angular/material/card';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { ApiService } from '../../core/api.service';
import { PrinterResponse } from '../../core/models';

@Component({
  standalone: true,
  imports: [CommonModule, MatTableModule, MatCardModule, MatProgressBarModule],
  template: `<mat-card><h1>Printers</h1><mat-progress-bar *ngIf="loading" mode="indeterminate"></mat-progress-bar><table mat-table [dataSource]="printers" *ngIf="!loading">
    <ng-container matColumnDef="name"><th mat-header-cell *matHeaderCellDef>Name</th><td mat-cell *matCellDef="let row">{{row.name}}</td></ng-container>
    <ng-container matColumnDef="status"><th mat-header-cell *matHeaderCellDef>Status</th><td mat-cell *matCellDef="let row">{{row.approvalStatus}}</td></ng-container>
    <ng-container matColumnDef="active"><th mat-header-cell *matHeaderCellDef>Active</th><td mat-cell *matCellDef="let row">{{row.isActive ? 'Yes' : 'No'}}</td></ng-container>
    <tr mat-header-row *matHeaderRowDef="columns"></tr><tr mat-row *matRowDef="let row; columns: columns;"></tr>
  </table><p *ngIf="error" class="error">{{error}}</p></mat-card>`
})
export class PrintersComponent implements OnInit {
  printers: PrinterResponse[] = [];
  columns = ['name', 'status', 'active'];
  loading = true;
  error = '';
  constructor(private api: ApiService) {}
  ngOnInit() { this.api.printers('').subscribe({ next: rows => { this.printers = rows; this.loading = false; }, error: () => { this.error = 'Printers could not be loaded.'; this.loading = false; } }); }
}
