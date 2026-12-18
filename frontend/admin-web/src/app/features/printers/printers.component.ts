import { CommonModule } from '@angular/common';
import { Component, OnInit } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSelectModule } from '@angular/material/select';
import { ApiService } from '../../core/api.service';
import { apiErrorMessage } from '../../core/api-error';
import { AuthService } from '../../core/auth.service';
import { AgentResponse, CreatePrinterRequest, PrinterResponse, UpdatePrinterRequest } from '../../core/models';

@Component({
  standalone: true,
  imports: [
    CommonModule,
    ReactiveFormsModule,
    MatButtonModule,
    MatCardModule,
    MatFormFieldModule,
    MatInputModule,
    MatProgressBarModule,
    MatSelectModule
  ],
  template: `
    <mat-card>
      <h1>Printers</h1>
      @if (auth.canManageOrganization()) {
        <button mat-raised-button color="primary" type="button" [disabled]="saving" (click)="beginCreate()">Add printer</button>
      }
      @if (formVisible && auth.canManageOrganization()) {
        <form class="printer-form" [formGroup]="form" (ngSubmit)="save()">
          <mat-form-field appearance="outline">
            <mat-label>Name</mat-label>
            <input matInput formControlName="name" maxlength="200">
            @if (form.controls.name.hasError('required')) { <mat-error>A printer name is required.</mat-error> }
            @if (form.controls.name.hasError('maxlength')) { <mat-error>Name must be 200 characters or fewer.</mat-error> }
          </mat-form-field>
          <mat-form-field appearance="outline">
            <mat-label>Description</mat-label>
            <input matInput formControlName="description">
          </mat-form-field>
          <mat-form-field appearance="outline">
            <mat-label>Agent</mat-label>
            <mat-select formControlName="agentId">
              <mat-option value="">No agent linked</mat-option>
              @for (agent of agents; track agent.id) {
                <mat-option [value]="agent.id">{{ agent.name }} — {{ agent.approvalStatus }}, {{ agent.isActive ? 'active' : 'inactive' }}</mat-option>
              }
            </mat-select>
          </mat-form-field>
          <mat-form-field appearance="outline">
            <mat-label>External printer identifier</mat-label>
            <input matInput formControlName="externalPrinterIdentifier">
          </mat-form-field>
          <div class="form-actions">
            <button mat-raised-button color="primary" type="submit" [disabled]="form.invalid || saving || (editingPrinter && !editingPrinter.isActive)">
              {{ saving ? 'Saving...' : editingPrinter ? 'Save configuration' : 'Create printer' }}
            </button>
            <button mat-button type="button" [disabled]="saving" (click)="cancelEdit()">Cancel</button>
          </div>
          @if (editingPrinter && !editingPrinter.isActive) {
            <p class="hint">The Backend update contract changes printer lifecycle state when saving. Enable this printer before editing its configuration.</p>
          }
        </form>
      }
      <mat-progress-bar *ngIf="loading" mode="indeterminate"></mat-progress-bar>
      <p *ngIf="!loading && printers.length === 0" role="status">No printers are registered for this organization.</p>
      <div class="table-wrap" *ngIf="printers.length">
        <table>
          <thead><tr><th>Name</th><th>Approval</th><th>Printer state</th><th>Agent link / last heartbeat</th>@if(auth.canManageOrganization()){<th>Actions</th>}</tr></thead>
          <tbody>
            @for (printer of printers; track printer.id) {
              <tr>
                <td>{{ printer.name }}<small *ngIf="printer.description">{{ printer.description }}</small></td>
                <td>{{ printer.approvalStatus }}</td>
                <td>{{ printer.isActive ? 'Active' : 'Inactive' }}</td>
                <td>{{ agentSummary(printer) }}</td>
                @if (auth.canManageOrganization()) {
                  <td class="actions">
                    <button mat-button type="button" [disabled]="saving || printer.approvalStatus === 'AppApproved' && printer.isActive || printer.approvalStatus === 'Revoked'" (click)="approve(printer)">
                      {{ printer.approvalStatus === 'Pending' ? 'Approve' : 'Enable' }}
                    </button>
                    <button mat-button type="button" [disabled]="saving || printer.approvalStatus !== 'Pending'" (click)="reject(printer)">Reject</button>
                    <button mat-button type="button" [disabled]="saving || !printer.isActive" (click)="disable(printer)">Disable</button>
                    <button mat-button type="button" [disabled]="saving || !printer.isActive || printer.approvalStatus !== 'AppApproved'" (click)="beginEdit(printer)">Edit</button>
                  </td>
                }
              </tr>
            }
          </tbody>
        </table>
      </div>
      <button *ngIf="hasMore && !loading" mat-button type="button" (click)="loadMore()">Load more</button>
      <p class="hint">Printer approval/active state is separate from Agent state. The API provides the Agent's last heartbeat, not an online/offline verdict.</p>
      @if (success) { <p class="success" role="status">{{ success }}</p> }
      @if (error) { <p class="error" role="alert">{{ error }}</p> }
    </mat-card>
  `,
  styles: [`
    .printer-form{display:grid;grid-template-columns:repeat(auto-fit,minmax(220px,1fr));gap:4px 16px;margin:20px 0}
    .form-actions{display:flex;gap:8px;align-items:center}.table-wrap{overflow-x:auto;margin-top:16px}
    table{width:100%;border-collapse:collapse}th,td{text-align:left;padding:10px;border-bottom:1px solid #ddd;vertical-align:top}
    td small{display:block;color:#555}.actions{display:flex;flex-wrap:wrap;gap:4px}.hint{color:#555}
    .error{color:#b00020}.success{color:#176b35}
  `]
})
export class PrintersComponent implements OnInit {
  printers: PrinterResponse[] = [];
  agents: AgentResponse[] = [];
  loading = false;
  loadingAgents = false;
  hasMore = false;
  saving = false;
  formVisible = false;
  editingPrinter: PrinterResponse | null = null;
  error = '';
  agentError = '';
  success = '';
  readonly form;
  private page = 1;

  constructor(
    private api: ApiService,
    readonly auth: AuthService,
    formBuilder: FormBuilder
  ) {
    this.form = formBuilder.nonNullable.group({
      name: ['', [Validators.required, Validators.maxLength(200)]],
      description: [''],
      agentId: [''],
      externalPrinterIdentifier: ['']
    });
  }

  ngOnInit(): void {
    this.loadPrinters();
  }

  loadMore(): void {
    if (this.loading || !this.hasMore) return;
    this.loadPrinters(true);
  }

  beginCreate(): void {
    if (!this.auth.canManageOrganization() || this.saving) return;
    this.editingPrinter = null;
    this.formVisible = true;
    this.form.reset({ name: '', description: '', agentId: '', externalPrinterIdentifier: '' });
  }

  beginEdit(printer: PrinterResponse): void {
    if (!this.auth.canManageOrganization() || !printer.isActive || printer.approvalStatus !== 'AppApproved' || this.saving) return;
    this.editingPrinter = printer;
    this.formVisible = true;
    this.form.reset({
      name: printer.name,
      description: printer.description ?? '',
      agentId: printer.agentId ?? '',
      externalPrinterIdentifier: printer.externalPrinterIdentifier ?? ''
    });
  }

  cancelEdit(): void {
    if (this.saving) return;
    this.formVisible = false;
    this.editingPrinter = null;
    this.error = '';
  }

  save(): void {
    if (!this.auth.canManageOrganization() || this.form.invalid || this.saving) return;
    const values = this.form.getRawValue();
    const request: CreatePrinterRequest = {
      name: values.name.trim(),
      description: values.description.trim() || null,
      agentId: values.agentId || null,
      externalPrinterIdentifier: values.externalPrinterIdentifier.trim() || null
    };
    if (!request.name) {
      this.error = 'A printer name is required.';
      return;
    }
    this.saving = true;
    this.error = '';
    this.success = '';
    const operation = this.editingPrinter
      ? this.api.updatePrinter(this.editingPrinter.id, { ...request, isActive: true } satisfies UpdatePrinterRequest)
      : this.api.createPrinter(request);
    operation.subscribe({
      next: printer => {
        this.replacePrinter(printer);
        this.formVisible = false;
        this.editingPrinter = null;
        this.success = 'Printer saved.';
        this.saving = false;
      },
      error: error => {
        this.error = apiErrorMessage(error, 'Printer could not be saved.');
        this.saving = false;
      }
    });
  }

  approve(printer: PrinterResponse): void {
    if (!this.auth.canManageOrganization() || this.saving ||
      (printer.isActive && printer.approvalStatus === 'AppApproved') || printer.approvalStatus === 'Revoked') return;
    this.runAction(printer, this.api.approvePrinter(printer.id), 'Printer approved and enabled.');
  }

  reject(printer: PrinterResponse): void {
    if (!this.auth.canManageOrganization() || this.saving || printer.approvalStatus !== 'Pending') return;
    if (!window.confirm(`Reject printer ${printer.name}?`)) return;
    this.runAction(printer, this.api.rejectPrinter(printer.id), 'Printer rejected.');
  }

  disable(printer: PrinterResponse): void {
    if (!this.auth.canManageOrganization() || this.saving || !printer.isActive) return;
    if (!window.confirm(`Disable printer ${printer.name}? New print jobs will not be sent to it.`)) return;
    this.runAction(printer, this.api.disablePrinter(printer.id), 'Printer disabled.');
  }

  agentSummary(printer: PrinterResponse): string {
    if (!printer.agentId) return 'No Agent linked';
    if (!this.auth.canManageOrganization()) return 'Agent details restricted for this role';
    if (this.loadingAgents) return 'Loading Agent details...';
    if (this.agentError) return 'Agent details unavailable';
    const agent = this.agents.find(item => item.id === printer.agentId);
    if (!agent) return 'Linked Agent not present in the loaded list';
    const active = agent.isActive ? 'active' : 'inactive';
    const heartbeat = agent.lastHeartbeatAtUtc ? new Date(agent.lastHeartbeatAtUtc).toLocaleString() : 'no heartbeat recorded';
    return `${agent.name}: ${agent.approvalStatus}, ${active}; last heartbeat ${heartbeat}`;
  }

  private loadPrinters(append = false): void {
    if (this.loading) return;
    const requestedPage = append ? this.page + 1 : 1;
    this.loading = true;
    this.error = '';
    this.api.printers(requestedPage).subscribe({
      next: rows => {
        this.printers = append ? [...this.printers, ...rows] : rows;
        this.page = requestedPage;
        this.hasMore = rows.length === 100;
        this.loading = false;
        if (this.auth.canManageOrganization()) this.loadAgents();
      },
      error: error => {
        this.error = apiErrorMessage(error, 'Printers could not be loaded.');
        this.loading = false;
      }
    });
  }

  private loadAgents(): void {
    this.loadingAgents = true;
    this.agentError = '';
    this.api.agents().subscribe({
      next: rows => {
        this.agents = rows;
        this.loadingAgents = false;
      },
      error: error => {
        this.agentError = apiErrorMessage(error, 'Agent status could not be loaded.');
        this.loadingAgents = false;
      }
    });
  }

  private runAction(printer: PrinterResponse, operation: ReturnType<ApiService['approvePrinter']>, success: string): void {
    this.saving = true;
    this.error = '';
    this.success = '';
    operation.subscribe({
      next: updated => {
        this.replacePrinter(updated);
        this.success = success;
        this.saving = false;
      },
      error: error => {
        this.error = apiErrorMessage(error, `Printer ${printer.name} could not be updated.`);
        this.saving = false;
      }
    });
  }

  private replacePrinter(updated: PrinterResponse): void {
    const exists = this.printers.some(printer => printer.id === updated.id);
    this.printers = exists
      ? this.printers.map(printer => printer.id === updated.id ? updated : printer)
      : [...this.printers, updated].sort((a, b) => a.name.localeCompare(b.name));
  }
}
