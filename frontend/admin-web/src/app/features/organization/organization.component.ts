import { Component, OnInit } from '@angular/core';
import { MatCardModule } from '@angular/material/card';
import { CommonModule } from '@angular/common';
import { ApiService } from '../../core/api.service';
import { OrganizationResponse } from '../../core/models';

@Component({
 standalone:true,imports:[CommonModule, MatCardModule],
 template:`<mat-card><h1>Organization</h1><ng-container *ngIf="organization"><p><strong>{{organization.name}}</strong></p><p>{{organization.slug}}</p></ng-container><p *ngIf="error">{{error}}</p></mat-card>`
})
export class OrganizationComponent implements OnInit { organization?:OrganizationResponse;error='';constructor(private api:ApiService){}
 ngOnInit(){this.api.organization('').subscribe({next:r=>this.organization=r,error:()=>this.error='Organization could not be loaded.'});}}
