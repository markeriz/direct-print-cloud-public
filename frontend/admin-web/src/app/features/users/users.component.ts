import { Component } from '@angular/core';
import { MatCardModule } from '@angular/material/card';

@Component({
 standalone:true,imports:[MatCardModule],
 template:`<mat-card><h1>Users</h1><p>Use the organization members endpoints to manage users. This view will remain limited until a complete member DTO and mutation contract is integrated.</p></mat-card>`
})
export class UsersComponent {}
