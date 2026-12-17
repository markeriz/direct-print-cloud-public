import { HttpClient, HttpHeaders } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { AuthResponse, OrganizationResponse, PrinterResponse, AgentResponse, PrintJobResponse, DocumentResponse } from './models';

@Injectable({ providedIn: 'root' })
export class ApiService {
  readonly baseUrl = 'http://localhost:5288/api/v1';

  constructor(private http: HttpClient) {}

  headers(organizationId?: string) {
    let headers = new HttpHeaders();
    if (organizationId) headers = headers.set('X-Organization-Id', organizationId);
    return headers;
  }

  login(email: string, password: string, organizationId?: string) {
    return this.http.post<AuthResponse>(`${this.baseUrl}/auth/login`, { email, password }, { headers: this.headers(organizationId), withCredentials: true });
  }

  register(email: string, password: string, displayName: string, organizationName: string) {
    return this.http.post<AuthResponse>(`${this.baseUrl}/auth/register`, { email, password, displayName, organizationName }, { withCredentials: true });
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
}
