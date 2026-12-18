import { CommonModule } from '@angular/common';
import { Component, OnInit } from '@angular/core';
import { FormBuilder, FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSelectModule } from '@angular/material/select';
import { ApiService } from '../../core/api.service';
import { apiErrorMessage } from '../../core/api-error';
import { AuthService } from '../../core/auth.service';
import { AddMemberRole, MembershipResponse, OrganizationRole } from '../../core/models';

interface MembershipDraft {
  role: OrganizationRole;
  isActive: boolean;
}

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
      <h1>Users &amp; Memberships</h1>
      <p>Membership changes apply immediately. Backend authorization remains authoritative.</p>
      @if (auth.canManageOrganization()) {
        <form class="add-form" [formGroup]="addForm" (ngSubmit)="addMember()">
          <mat-form-field appearance="outline">
            <mat-label>Existing user's email</mat-label>
            <input matInput formControlName="email" type="email" autocomplete="email">
            @if (addForm.controls.email.hasError('required')) { <mat-error>Email is required.</mat-error> }
            @if (addForm.controls.email.hasError('email')) { <mat-error>Enter a valid email address.</mat-error> }
          </mat-form-field>
          <mat-form-field appearance="outline">
            <mat-label>Role</mat-label>
            <mat-select formControlName="role">
              @for (role of addableRoles; track role) { <mat-option [value]="role">{{ role }}</mat-option> }
            </mat-select>
          </mat-form-field>
          <button mat-raised-button color="primary" type="submit" [disabled]="addForm.invalid || savingId !== null">Add member</button>
        </form>
        <p class="hint">Only an already registered user can be added; invitations and account creation are not available in the Backend API.</p>
      } @else {
        <p class="hint">Your role can view memberships but cannot change them.</p>
      }

      <mat-progress-bar *ngIf="loading" mode="indeterminate"></mat-progress-bar>
      <p *ngIf="!loading && memberships.length === 0" role="status">No memberships were returned for this organization.</p>
      <div class="table-wrap" *ngIf="memberships.length">
        <table>
          <thead><tr><th>Name</th><th>Email</th><th>Role</th><th>Status</th>@if (auth.canManageOrganization()) { <th>Actions</th> }</tr></thead>
          <tbody>
            @for (member of memberships; track member.id) {
              <tr>
                <td>{{ member.displayName }}</td>
                <td>{{ member.email }}</td>
                <td>
                  @if (auth.canManageOrganization()) {
                    <select [value]="draftFor(member).role" [attr.aria-label]="'Role for ' + member.email" (change)="setDraftRole(member, $event)">
                      @for (option of roles; track option) { <option [value]="option">{{ option }}</option> }
                    </select>
                    <label class="active-control"><input type="checkbox" [checked]="draftFor(member).isActive" [attr.aria-label]="'Active membership for ' + member.email" (change)="setDraftActive(member, $event)"> Active</label>
                  } @else {
                    {{ member.role }}
                  }
                </td>
                <td>{{ member.isActive ? 'Active' : 'Inactive' }}</td>
                @if (auth.canManageOrganization()) {
                  <td class="actions">
                    <button mat-button type="button" [disabled]="savingId !== null" (click)="saveMember(member)">Save</button>
                    <button mat-button type="button" [disabled]="savingId !== null || !member.isActive" (click)="deactivate(member)">
                      {{ savingId === member.id ? 'Saving...' : 'Deactivate' }}
                    </button>
                  </td>
                }
              </tr>
            }
          </tbody>
        </table>
      </div>
      <button *ngIf="hasMore && !loading" mat-button type="button" (click)="loadMore()">Load more</button>
      @if (success) { <p class="success" role="status">{{ success }}</p> }
      @if (error) { <p class="error" role="alert">{{ error }}</p> }
    </mat-card>
  `,
  styles: [`
    .add-form{display:flex;align-items:flex-start;gap:12px;flex-wrap:wrap}
    .hint{color:#555}.table-wrap{overflow-x:auto}table{width:100%;border-collapse:collapse}
    th,td{text-align:left;padding:10px;border-bottom:1px solid #ddd;white-space:nowrap}
    .actions{display:flex;gap:4px}.active-control{margin-left:10px}
    .error{color:#b00020}.success{color:#176b35}
    @media(max-width:700px){th,td{padding:8px}.add-form>*{flex:1 1 100%}}
  `]
})
export class UsersComponent implements OnInit {
  readonly roles: OrganizationRole[] = ['Owner', 'Admin', 'User'];
  readonly addableRoles: AddMemberRole[] = ['Admin', 'User'];
  readonly addForm: FormGroup<{
    email: FormControl<string>;
    role: FormControl<AddMemberRole>;
  }>;
  memberships: MembershipResponse[] = [];
  loading = false;
  hasMore = false;
  savingId: string | null = null;
  drafts: Record<string, MembershipDraft> = {};
  error = '';
  success = '';
  private page = 1;

  constructor(
    private api: ApiService,
    readonly auth: AuthService,
    formBuilder: FormBuilder
  ) {
    this.addForm = formBuilder.nonNullable.group({
      email: ['', [Validators.required, Validators.email]],
      role: ['User' as AddMemberRole, Validators.required]
    });
  }

  ngOnInit(): void {
    this.loadMembers();
  }

  loadMore(): void {
    if (this.loading || !this.hasMore) return;
    this.loadMembers(true);
  }

  addMember(): void {
    if (!this.auth.canManageOrganization() || this.addForm.invalid || this.savingId !== null) return;
    this.savingId = 'add';
    this.error = '';
    this.success = '';
    this.api.addMember({
      email: this.addForm.controls.email.value.trim(),
      role: this.addForm.controls.role.value
    }).subscribe({
      next: member => {
        this.memberships = [...this.memberships, member].sort((a, b) => a.email.localeCompare(b.email));
        this.addForm.reset({ email: '', role: 'User' });
        this.success = 'Member added.';
        this.savingId = null;
      },
      error: error => {
        this.error = apiErrorMessage(error, 'Member could not be added.');
        this.savingId = null;
      }
    });
  }

  saveMember(member: MembershipResponse): void {
    const draft = this.draftFor(member);
    if (!this.auth.canManageOrganization() || this.savingId !== null) return;
    if (member.isActive && !draft.isActive && !window.confirm(`Deactivate ${member.displayName}'s membership?`)) return;
    this.savingId = member.id;
    this.error = '';
    this.success = '';
    this.api.updateMember(member.id, draft).subscribe({
      next: updated => {
        this.replaceMember(updated);
        this.success = 'Membership updated.';
        this.savingId = null;
        this.refreshOwnAuthorization(updated);
      },
      error: error => {
        this.error = apiErrorMessage(error, 'Membership could not be updated.');
        this.savingId = null;
      }
    });
  }

  deactivate(member: MembershipResponse): void {
    if (!this.auth.canManageOrganization() || this.savingId !== null || !member.isActive) return;
    if (!window.confirm(`Deactivate ${member.displayName}'s membership? They will lose access to this organization.`)) return;
    this.savingId = member.id;
    this.error = '';
    this.success = '';
    this.api.removeMember(member.id).subscribe({
      next: () => {
        this.memberships = this.memberships.filter(item => item.id !== member.id);
        this.success = 'Membership deactivated.';
        this.savingId = null;
        if (member.userId === this.auth.userId()) {
          this.auth.endSessionAfterMembershipDeactivation();
        } else if (this.memberships.length === 0) {
          this.hasMore = false;
        }
      },
      error: error => {
        this.error = apiErrorMessage(error, 'Membership could not be deactivated.');
        this.savingId = null;
      }
    });
  }

  private loadMembers(append = false): void {
    if (this.loading) return;
    const requestedPage = append ? this.page + 1 : 1;
    this.loading = true;
    this.error = '';
    this.api.memberships(requestedPage).subscribe({
      next: rows => {
        this.memberships = append ? [...this.memberships, ...rows] : rows;
        rows.forEach(member => {
          this.drafts[member.id] = { role: member.role, isActive: member.isActive };
        });
        this.page = requestedPage;
        this.hasMore = rows.length === 100;
        this.loading = false;
      },
      error: error => {
        this.error = apiErrorMessage(error, 'Memberships could not be loaded.');
        this.loading = false;
      }
    });
  }

  private replaceMember(updated: MembershipResponse): void {
    this.memberships = this.memberships.map(member => member.id === updated.id ? updated : member);
    this.drafts[updated.id] = { role: updated.role, isActive: updated.isActive };
  }

  draftFor(member: MembershipResponse): MembershipDraft {
    return this.drafts[member.id] ?? { role: member.role, isActive: member.isActive };
  }

  setDraftRole(member: MembershipResponse, event: Event): void {
    const role = this.roles.find(candidate => candidate === (event.target as HTMLSelectElement).value);
    if (role) this.drafts[member.id] = { ...this.draftFor(member), role };
  }

  setDraftActive(member: MembershipResponse, event: Event): void {
    this.drafts[member.id] = {
      ...this.draftFor(member),
      isActive: (event.target as HTMLInputElement).checked
    };
  }

  private refreshOwnAuthorization(updated: MembershipResponse): void {
    if (updated.userId !== this.auth.userId()) return;
    if (!updated.isActive) {
      this.auth.endSessionAfterMembershipDeactivation();
      return;
    }
    this.auth.reloadAuthorization().subscribe({
      next: state => {
        if (state !== 'ready') this.error = state === 'unavailable'
          ? 'Your permissions could not be reloaded. Refresh the page when the service is available.'
          : 'Your organization access has changed. Sign in again.';
      },
      error: error => this.error = apiErrorMessage(error, 'Your permissions could not be reloaded.')
    });
  }
}
