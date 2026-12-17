import { Component, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { MatCardModule } from '@angular/material/card';
import { MatTableModule } from '@angular/material/table';
import { ApiService } from '../../core/api.service';
import { DocumentResponse } from '../../core/models';

@Component({
 standalone:true,imports:[CommonModule,MatCardModule,MatTableModule],
 template:`<mat-card><h1>Documents</h1><table mat-table [dataSource]="rows">
 <ng-container matColumnDef="name"><th mat-header-cell *matHeaderCellDef>Name</th><td mat-cell *matCellDef="let row">{{row.originalFileName}}</td></ng-container>
 <ng-container matColumnDef="status"><th mat-header-cell *matHeaderCellDef>Status</th><td mat-cell *matCellDef="let row">{{row.scanStatus}}</td></ng-container>
 <ng-container matColumnDef="size"><th mat-header-cell *matHeaderCellDef>Size</th><td mat-cell *matCellDef="let row">{{row.fileSizeBytes}}</td></ng-container>
 <tr mat-header-row *matHeaderRowDef="columns"></tr><tr mat-row *matRowDef="let row; columns: columns"></tr></table><p *ngIf="error">{{error}}</p></mat-card>`
})
export class DocumentsComponent implements OnInit { rows:DocumentResponse[]=[];columns=['name','status','size'];error='';constructor(private api:ApiService){}
 ngOnInit(){this.api.documents('').subscribe({next:r=>this.rows=r,error:()=>this.error='Documents could not be loaded.'});}}
