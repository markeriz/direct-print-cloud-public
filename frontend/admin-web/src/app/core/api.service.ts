import { HttpClient, HttpHeaders } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable, switchMap } from 'rxjs';
import { AuthResponse, CsrfResponse, OrganizationResponse, PrinterResponse, AgentResponse, PrintJobResponse, DocumentResponse } from './models';

@Injectable({ providedIn: 'root' })
export class ApiService {
  readonly baseUrl = '/api/v1';

  constructor(private http: HttpClient) {}

  headers(organizationId?: string) {
    let headers = new HttpHeaders();
    if (organizationId) headers = headers.set('X-Organization-Id', organizationId);
    return headers;
  }

  login(email: string, password: string, organizationId?: string) {
    return this.postWithCsrf<AuthResponse>('login', { email, password }, this.headers(organizationId));
  }

  register(email: string, password: string, displayName: string, organizationName: string) {
    return this.postWithCsrf<AuthResponse>('register', { email, password, displayName, organizationName });
  }

  refresh(): Observable<AuthResponse> {
    return this.postWithCsrf<AuthResponse>('refresh', null);
  }

  logout(): Observable<void> {
    return this.postWithCsrf<void>('logout', null);
  }

  me() { return this.http.get<unknown>(`${this.baseUrl}/auth/me`, { withCredentials: true }); }

  organization(organizationId: string) {
    return this.http.get<OrganizationResponse>(`${this.baseUrl}/organizations/current`, { headers: this.headers(organizationId), withCredentials: true });
  }

  printers(organizationId: string) {
    return this.http.get<PrinterResponse[]>(`${this.baseUrl}/printers`, { headers: this.headers(organizationId), withCredentials: true });
  }

  agents(organizationId: string) {
    return this.http.get<AgentResponse[]>(`${this.baseUrl}/agents`, { headers: this.headers(organizationId), withCredentials: true });
  }

  jobs(organizationId: string) {
    return this.http.get<PrintJobResponse[]>(`${this.baseUrl}/print-jobs`, { headers: this.headers(organizationId), withCredentials: true });
  }

  documents(organizationId: string) {
    return this.http.get<DocumentResponse[]>(`${this.baseUrl}/documents`, { headers: this.headers(organizationId), withCredentials: true });
  }

  private postWithCsrf<T>(endpoint: 'login' | 'register' | 'refresh' | 'logout', body: unknown, headers = new HttpHeaders()): Observable<T> {
    return this.http.get<CsrfResponse>(`${this.baseUrl}/auth/csrf`, { withCredentials: true }).pipe(
      switchMap(csrf => this.http.post<T>(`${this.baseUrl}/auth/${endpoint}`, body, {
        headers: headers.set(csrf.headerName, csrf.requestToken),
        withCredentials: true
      }))
    );
  }
}
