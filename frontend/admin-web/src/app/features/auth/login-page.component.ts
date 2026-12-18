import { Component } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatCardModule } from '@angular/material/card';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { finalize } from 'rxjs';
import { AuthService } from '../../core/auth.service';

@Component({
  standalone: true,
  imports: [ReactiveFormsModule, MatCardModule, MatFormFieldModule, MatInputModule, MatButtonModule],
  template: `
    <main class="login">
      <mat-card>
        <h1>DirectPrintCloud Administration</h1>
        <form [formGroup]="form" (ngSubmit)="submit()">
          <mat-form-field appearance="outline"><mat-label>Email</mat-label><input matInput formControlName="email"></mat-form-field>
          <mat-form-field appearance="outline"><mat-label>Password</mat-label><input matInput type="password" formControlName="password"></mat-form-field>
          @if (errorMessage) { <p role="alert">{{ errorMessage }}</p> }
          <button mat-raised-button color="primary" [disabled]="form.invalid || signingIn">Sign in</button>
        </form>
      </mat-card>
    </main>
  `,
  styles: [`.login{min-height:100vh;display:grid;place-items:center;background:#eef3f8}.login mat-card{width:min(420px,90vw);padding:24px}.login form{display:grid;gap:12px}`]
})
export class LoginPageComponent {
  form;
  errorMessage: string | null = null;
  signingIn = false;

  constructor(private fb: FormBuilder, private auth: AuthService) {
    this.form = this.fb.nonNullable.group({ email: ['', [Validators.required, Validators.email]], password: ['', Validators.required] });
  }

  submit(): void {
    if (this.form.invalid || this.signingIn) return;
    this.errorMessage = null;
    this.signingIn = true;
    this.auth.login(this.form.controls.email.value, this.form.controls.password.value)
      .pipe(finalize(() => this.signingIn = false))
      .subscribe({
        error: () => this.errorMessage = 'Sign-in failed. Check your credentials and try again.'
      });
  }
}
