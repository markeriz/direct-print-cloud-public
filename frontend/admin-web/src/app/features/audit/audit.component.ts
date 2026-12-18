import { Component } from '@angular/core';
import { MatCardModule } from '@angular/material/card';

@Component({
 standalone:true,imports:[MatCardModule],
 template:`<mat-card><h1>Audit Logs</h1><p>This public Backend baseline does not expose an audit-log listing endpoint. Audit viewing is deferred pending a safe paginated contract.</p></mat-card>`
})
export class AuditComponent {}
