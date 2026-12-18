import { CommonModule } from '@angular/common';
import { Component, OnInit } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { ApiService } from '../../core/api.service';
import { apiErrorMessage } from '../../core/api-error';
import { AuthService } from '../../core/auth.service';
import { OrganizationResponse } from '../../core/models';

@Component({
  standalone: true,
  imports: [
    CommonModule,
    ReactiveFormsModule,
    MatButtonModule,
    MatCardModule,
    MatFormFieldModule,
    MatInputModule,
    MatProgressBarModule
  ],
  template: `
    <mat-card>
      <h1>Organization</h1>
      <mat-progress-bar *ngIf="loading" mode="indeterminate"></mat-progress-bar>
      @if (organization) {
        <dl class="details">
          <dt>Name</dt><dd>{{ organization.name }}</dd>
          <dt>Slug</dt><dd>{{ organization.slug }}</dd>
          <dt>Status</dt><dd>{{ organization.isActive ? 'Active' : 'Inactive' }}</dd>
        </dl>
        @if (!organization.isActive) {
          <p class="error" role="alert">This organization is inactive. Protected operations are unavailable.</p>
        }
      }
      @if (auth.canManageOrganization()) {
        <form [formGroup]="form" (ngSubmit)="save()">
          <mat-form-field appearance="outline">
            <mat-label>Organization name</mat-label>
            <input matInput formControlName="name" maxlength="200" autocomplete="organization">
            @if (form.controls.name.hasError('required')) { <mat-error>A name is required.</mat-error> }
            @if (form.controls.name.hasError('maxlength')) { <mat-error>Name must be 200 characters or fewer.</mat-error> }
          </mat-form-field>
          <button mat-raised-button color="primary" [disabled]="form.invalid || saving || loading">
            {{ saving ? 'Saving...' : 'Save name' }}
          </button>
        </form>
      } @else {
        <p>Organization details are read-only for your role.</p>
      }
      @if (success) { <p class="success" role="status">{{ success }}</p> }
      @if (error) { <p class="error" role="alert">{{ error }}</p> }
      <p class="context-note">The Backend exposes only the currently selected organization. Organization switching is not available in this API contract.</p>
    </mat-card>
  `,
  styles: [`
    .details{display:grid;grid-template-columns:minmax(90px,140px) 1fr;gap:8px 16px}
    dt{font-weight:600}dd{margin:0;overflow-wrap:anywhere}
    form{display:flex;align-items:flex-start;gap:16px;flex-wrap:wrap;margin-top:20px}
    .error{color:#b00020}.success{color:#176b35}.context-note{margin-top:24px;color:#555}
  `]
})
export class OrganizationComponent implements OnInit {
  organization: OrganizationResponse | null = null;
  loading = true;
  saving = false;
  error = '';
  success = '';
  readonly form;

  constructor(
    private api: ApiService,
    readonly auth: AuthService,
    formBuilder: FormBuilder
  ) {
    this.form = formBuilder.nonNullable.group({
      name: ['', [Validators.required, Validators.maxLength(200)]]
    });
  }

  ngOnInit(): void {
    this.load();
  }

  load(): void {
    this.loading = true;
    this.error = '';
    this.api.organization().subscribe({
      next: organization => {
        this.organization = organization;
        this.form.controls.name.setValue(organization.name);
        this.loading = false;
      },
      error: error => {
        this.error = apiErrorMessage(error, 'Organization details could not be loaded.');
        this.loading = false;
      }
    });
  }

  save(): void {
    if (!this.auth.canManageOrganization() || this.form.invalid || this.saving) return;
    this.saving = true;
    this.error = '';
    this.success = '';
    this.api.updateOrganization(this.form.controls.name.value.trim()).subscribe({
      next: organization => {
        this.organization = organization;
        this.form.controls.name.setValue(organization.name);
        this.success = 'Organization name updated.';
        this.saving = false;
      },
      error: error => {
        this.error = apiErrorMessage(error, 'Organization name could not be updated.');
        this.saving = false;
      }
    });
  }
}
