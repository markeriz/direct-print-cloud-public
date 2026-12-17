import { Injectable, signal } from '@angular/core';
import { Router } from '@angular/router';
import { ApiService } from './api.service';
import { AuthResponse } from './models';

@Injectable({ providedIn: 'root' })
export class AuthService {
  readonly authenticated = signal(false);
  readonly organizationId = signal<string | null>(null);
  readonly accessToken = signal<string | null>(null);

  constructor(private api: ApiService, private router: Router) {}

  login(email: string, password: string, organizationId?: string) {
    return this.api.login(email, password, organizationId).subscribe({
      next: (response: AuthResponse) => {
        this.accessToken.set(response.accessToken);
        this.organizationId.set(organizationId ?? null);
        this.authenticated.set(true);
        this.router.navigate(['/']);
      }
    });
  }

  logout() {
    this.accessToken.set(null);
    this.organizationId.set(null);
    this.authenticated.set(false);
    this.router.navigate(['/login']);
  }
}
