import { CommonModule, DatePipe } from '@angular/common';
import { Component, OnInit } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { ApiService } from '../../core/api.service';
import { apiErrorMessage } from '../../core/api-error';
import { AgentResponse } from '../../core/models';

@Component({
  standalone: true,
  imports: [CommonModule, DatePipe, MatButtonModule, MatCardModule, MatProgressBarModule],
  template: `
    <mat-card>
      <h1>Agents</h1>
      <button mat-raised-button color="primary" type="button" [disabled]="saving" (click)="createEnrollmentCode()">
        {{ saving === 'enrollment' ? 'Creating...' : 'Create enrollment code' }}
      </button>
      @if (oneTimeSecret) {
        <section class="secret" aria-label="One-time credential">
          <strong>{{ secretLabel }}</strong>
          <code>{{ oneTimeSecret }}</code>
          <p *ngIf="secretExpiresAt">Expires {{ secretExpiresAt | date:'medium' }}. This value is shown once and is not stored by the application.</p>
          <button mat-button type="button" (click)="clearSecret()">Clear secret</button>
        </section>
      }

      <mat-progress-bar *ngIf="loading" mode="indeterminate"></mat-progress-bar>
      <p *ngIf="!loading && agents.length === 0" role="status">No Agents are enrolled in this organization.</p>
      <div class="table-wrap" *ngIf="agents.length">
        <table>
          <thead><tr><th>Name</th><th>Machine</th><th>Approval</th><th>Active</th><th>Credential version</th><th>Last heartbeat</th><th>Actions</th></tr></thead>
          <tbody>
            @for (agent of agents; track agent.id) {
              <tr>
                <td>{{ agent.name }}</td>
                <td>{{ agent.machineIdentifier }}</td>
                <td>{{ agent.approvalStatus }}</td>
                <td>{{ agent.isActive ? 'Active' : 'Inactive' }}</td>
                <td>{{ agent.credentialVersion }}</td>
                <td>{{ agent.lastHeartbeatAtUtc ? (agent.lastHeartbeatAtUtc | date:'medium') : 'No heartbeat recorded' }}</td>
                <td class="actions">
                  <button mat-button type="button" [disabled]="saving !== null || agent.approvalStatus === 'AppApproved' && agent.isActive || agent.approvalStatus === 'Revoked'" (click)="approve(agent)">Approve</button>
                  <button mat-button type="button" [disabled]="saving !== null || agent.approvalStatus !== 'Pending'" (click)="reject(agent)">Reject</button>
                  <button mat-button type="button" [disabled]="saving !== null || !agent.isActive" (click)="revoke(agent)">Revoke</button>
                  <button mat-button type="button" [disabled]="saving !== null || !agent.isActive" (click)="rotateCredential(agent)">Rotate credential</button>
                </td>
              </tr>
            }
          </tbody>
        </table>
      </div>
      <button *ngIf="hasMore && !loading" mat-button type="button" (click)="loadMore()">Load more</button>
      <p class="hint">The Backend reports the last heartbeat timestamp but does not define an online/offline threshold. Credential values are only displayed in this page's memory until cleared or navigated away from.</p>
      @if (success) { <p class="success" role="status">{{ success }}</p> }
      @if (error) { <p class="error" role="alert">{{ error }}</p> }
    </mat-card>
  `,
  styles: [`
    .secret{display:grid;gap:8px;margin:16px 0;padding:16px;border:1px solid #9a6b00;background:#fff8df;overflow-wrap:anywhere}
    .secret code{font-size:1.05rem;user-select:all}.table-wrap{overflow-x:auto;margin-top:16px}
    table{width:100%;border-collapse:collapse}th,td{text-align:left;padding:10px;border-bottom:1px solid #ddd;vertical-align:top}
    .actions{display:flex;flex-wrap:wrap;gap:4px}.hint{color:#555}.error{color:#b00020}.success{color:#176b35}
  `]
})
export class AgentsComponent implements OnInit {
  agents: AgentResponse[] = [];
  loading = false;
  hasMore = false;
  saving: string | null = null;
  oneTimeSecret: string | null = null;
  secretExpiresAt: string | null = null;
  secretLabel = '';
  error = '';
  success = '';
  private page = 1;

  constructor(private api: ApiService) {}

  ngOnInit(): void {
    this.loadAgents();
  }

  loadMore(): void {
    if (this.loading || !this.hasMore) return;
    this.loadAgents(true);
  }

  createEnrollmentCode(): void {
    if (this.saving !== null) return;
    this.clearSecret();
    this.saving = 'enrollment';
    this.error = '';
    this.success = '';
    this.api.createEnrollmentCode().subscribe({
      next: result => {
        this.oneTimeSecret = result.code;
        this.secretExpiresAt = result.expiresAtUtc;
        this.secretLabel = 'One-time Agent enrollment code';
        this.success = 'Enrollment code created. Share it only with the intended Agent administrator.';
        this.saving = null;
      },
      error: error => {
        this.error = apiErrorMessage(error, 'Enrollment code could not be created.');
        this.saving = null;
      }
    });
  }

  approve(agent: AgentResponse): void {
    if (this.saving !== null || (agent.isActive && agent.approvalStatus === 'AppApproved') || agent.approvalStatus === 'Revoked') return;
    this.runAgentAction(agent, this.api.approveAgent(agent.id), 'Agent approved.');
  }

  reject(agent: AgentResponse): void {
    if (this.saving !== null || agent.approvalStatus !== 'Pending') return;
    if (!window.confirm(`Reject Agent ${agent.name}?`)) return;
    this.runAgentAction(agent, this.api.rejectAgent(agent.id), 'Agent rejected.');
  }

  revoke(agent: AgentResponse): void {
    if (this.saving !== null || !agent.isActive) return;
    if (!window.confirm(`Revoke Agent ${agent.name}? Its existing credential will no longer be valid.`)) return;
    this.runAgentAction(agent, this.api.revokeAgent(agent.id), 'Agent revoked.');
  }

  rotateCredential(agent: AgentResponse): void {
    if (this.saving !== null || !agent.isActive) return;
    if (!window.confirm(`Rotate the credential for ${agent.name}? The current credential will stop working.`)) return;
    this.clearSecret();
    this.saving = agent.id;
    this.error = '';
    this.success = '';
    this.api.rotateAgentCredential(agent.id).subscribe({
      next: result => {
        this.oneTimeSecret = result.credential;
        this.secretLabel = `New one-time credential for ${agent.name}`;
        this.success = 'Credential rotated. Deliver it securely to the Agent; it will not be shown again.';
        this.api.agent(agent.id).subscribe({
          next: updated => {
            this.agents = this.agents.map(item => item.id === updated.id ? updated : item);
            this.saving = null;
          },
          error: error => {
            this.error = `Credential rotated, but Agent status could not be refreshed. ${apiErrorMessage(error, 'Reload the Agent page to verify its status.')}`;
            this.saving = null;
          }
        });
      },
      error: error => {
        this.error = apiErrorMessage(error, `Credential for ${agent.name} could not be rotated.`);
        this.saving = null;
      }
    });
  }

  clearSecret(): void {
    this.oneTimeSecret = null;
    this.secretExpiresAt = null;
    this.secretLabel = '';
  }

  private loadAgents(append = false): void {
    if (this.loading) return;
    const requestedPage = append ? this.page + 1 : 1;
    this.loading = true;
    this.error = '';
    this.api.agents(requestedPage).subscribe({
      next: rows => {
        this.agents = append ? [...this.agents, ...rows] : rows;
        this.page = requestedPage;
        this.hasMore = rows.length === 100;
        this.loading = false;
      },
      error: error => {
        this.error = apiErrorMessage(error, 'Agents could not be loaded.');
        this.loading = false;
      }
    });
  }

  private runAgentAction(agent: AgentResponse, operation: ReturnType<ApiService['approveAgent']>, success: string): void {
    this.saving = agent.id;
    this.error = '';
    this.success = '';
    operation.subscribe({
      next: updated => {
        this.agents = this.agents.map(item => item.id === updated.id ? updated : item);
        this.success = success;
        this.saving = null;
      },
      error: error => {
        this.error = apiErrorMessage(error, `Agent ${agent.name} could not be updated.`);
        this.saving = null;
      }
    });
  }
}
