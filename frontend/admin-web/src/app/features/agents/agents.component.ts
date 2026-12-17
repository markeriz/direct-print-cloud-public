import { Component, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { MatCardModule } from '@angular/material/card';
import { MatTableModule } from '@angular/material/table';
import { ApiService } from '../../core/api.service';
import { AgentResponse } from '../../core/models';

@Component({
 standalone:true,
 imports:[CommonModule,MatCardModule,MatTableModule],
 template:`<mat-card><h1>Agents</h1><table mat-table [dataSource]="rows">
 <ng-container matColumnDef="name"><th mat-header-cell *matHeaderCellDef>Name</th><td mat-cell *matCellDef="let row">{{row.name}}</td></ng-container>
 <ng-container matColumnDef="status"><th mat-header-cell *matHeaderCellDef>Status</th><td mat-cell *matCellDef="let row">{{row.approvalStatus}}</td></ng-container>
 <ng-container matColumnDef="heartbeat"><th mat-header-cell *matHeaderCellDef>Last heartbeat</th><td mat-cell *matCellDef="let row">{{row.lastHeartbeatAtUtc || 'Unavailable'}}</td></ng-container>
 <tr mat-header-row *matHeaderRowDef="columns"></tr><tr mat-row *matRowDef="let row; columns: columns"></tr></table><p *ngIf="error">{{error}}</p></mat-card>`
})
export class AgentsComponent implements OnInit { rows:AgentResponse[]=[]; columns=['name','status','heartbeat'];error=''; constructor(private api:ApiService){}
 ngOnInit(){this.api.agents('').subscribe({next:r=>this.rows=r,error:()=>this.error='Agents could not be loaded.'});}}
