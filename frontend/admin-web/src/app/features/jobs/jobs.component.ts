import { Component, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { MatCardModule } from '@angular/material/card';
import { MatTableModule } from '@angular/material/table';
import { ApiService } from '../../core/api.service';
import { PrintJobResponse } from '../../core/models';

@Component({
 standalone:true,imports:[CommonModule,MatCardModule,MatTableModule],
 template:`<mat-card><h1>Print Jobs</h1><table mat-table [dataSource]="rows">
 <ng-container matColumnDef="id"><th mat-header-cell *matHeaderCellDef>ID</th><td mat-cell *matCellDef="let row">{{row.id}}</td></ng-container>
 <ng-container matColumnDef="status"><th mat-header-cell *matHeaderCellDef>Status</th><td mat-cell *matCellDef="let row">{{row.status}}</td></ng-container>
 <ng-container matColumnDef="copies"><th mat-header-cell *matHeaderCellDef>Copies</th><td mat-cell *matCellDef="let row">{{row.copies}}</td></ng-container>
 <tr mat-header-row *matHeaderRowDef="columns"></tr><tr mat-row *matRowDef="let row; columns: columns"></tr></table><p *ngIf="error">{{error}}</p></mat-card>`
})
export class JobsComponent implements OnInit { rows:PrintJobResponse[]=[]; columns=['id','status','copies'];error='';constructor(private api:ApiService){}
 ngOnInit(){this.api.jobs('').subscribe({next:r=>this.rows=r,error:()=>this.error='Print jobs could not be loaded.'});}}
