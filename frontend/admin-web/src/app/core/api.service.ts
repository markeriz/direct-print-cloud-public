import { HttpClient, HttpHeaders, HttpParams } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { Observable, switchMap } from 'rxjs';
import {
  AddMemberRequest,
  AgentResponse,
  AuthResponse,
  CreateEnrollmentCodeResponse,
  CreatePrinterRequest,
  CsrfResponse,
  DocumentResponse,
  MembershipResponse,
  OrganizationResponse,
  PrintJobEventResponse,
  PrintJobResponse,
  PrinterResponse,
  RotateAgentCredentialResponse,
  UpdateMemberRequest,
  UpdatePrinterRequest
} from './models';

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

  me() { return this.http.get<{ userId: string; email: string; displayName: string }>(`${this.baseUrl}/auth/me`, { withCredentials: true }); }

  organization() {
    return this.http.get<OrganizationResponse>(`${this.baseUrl}/organizations/current`, { withCredentials: true });
  }

  updateOrganization(name: string) {
    return this.http.patch<OrganizationResponse>(`${this.baseUrl}/organizations/current`, { name }, { withCredentials: true });
  }

  memberships(page = 1, pageSize = 100) {
    return this.http.get<MembershipResponse[]>(`${this.baseUrl}/organizations/current/members`, {
      params: this.paging(page, pageSize),
      withCredentials: true
    });
  }

  addMember(request: AddMemberRequest) {
    return this.http.post<MembershipResponse>(`${this.baseUrl}/organizations/current/members`, request, { withCredentials: true });
  }

  updateMember(membershipId: string, request: UpdateMemberRequest) {
    return this.http.patch<MembershipResponse>(`${this.baseUrl}/organizations/current/members/${membershipId}`, request, { withCredentials: true });
  }

  removeMember(membershipId: string) {
    return this.http.delete<void>(`${this.baseUrl}/organizations/current/members/${membershipId}`, { withCredentials: true });
  }

  printers(page = 1, pageSize = 100) {
    return this.http.get<PrinterResponse[]>(`${this.baseUrl}/printers`, {
      params: this.paging(page, pageSize),
      withCredentials: true
    });
  }

  createPrinter(request: CreatePrinterRequest) {
    return this.http.post<PrinterResponse>(`${this.baseUrl}/printers`, request, { withCredentials: true });
  }

  updatePrinter(printerId: string, request: UpdatePrinterRequest) {
    return this.http.patch<PrinterResponse>(`${this.baseUrl}/printers/${printerId}`, request, { withCredentials: true });
  }

  approvePrinter(printerId: string) {
    return this.http.post<PrinterResponse>(`${this.baseUrl}/printers/${printerId}/approve`, null, { withCredentials: true });
  }

  rejectPrinter(printerId: string) {
    return this.http.post<PrinterResponse>(`${this.baseUrl}/printers/${printerId}/reject`, null, { withCredentials: true });
  }

  disablePrinter(printerId: string) {
    return this.http.post<PrinterResponse>(`${this.baseUrl}/printers/${printerId}/disable`, null, { withCredentials: true });
  }

  agents(page = 1, pageSize = 100) {
    return this.http.get<AgentResponse[]>(`${this.baseUrl}/agents`, {
      params: this.paging(page, pageSize),
      withCredentials: true
    });
  }

  agent(agentId: string) {
    return this.http.get<AgentResponse>(`${this.baseUrl}/agents/${agentId}`, { withCredentials: true });
  }

  createEnrollmentCode() {
    return this.http.post<CreateEnrollmentCodeResponse>(`${this.baseUrl}/agents/enrollment-codes`, null, { withCredentials: true });
  }

  approveAgent(agentId: string) {
    return this.http.post<AgentResponse>(`${this.baseUrl}/agents/${agentId}/approve`, null, { withCredentials: true });
  }

  rejectAgent(agentId: string) {
    return this.http.post<AgentResponse>(`${this.baseUrl}/agents/${agentId}/reject`, null, { withCredentials: true });
  }

  revokeAgent(agentId: string) {
    return this.http.post<AgentResponse>(`${this.baseUrl}/agents/${agentId}/revoke`, null, { withCredentials: true });
  }

  rotateAgentCredential(agentId: string) {
    return this.http.post<RotateAgentCredentialResponse>(`${this.baseUrl}/agents/${agentId}/rotate-credentials`, null, { withCredentials: true });
  }

  jobs(page = 1, pageSize = 100) {
    return this.http.get<PrintJobResponse[]>(`${this.baseUrl}/print-jobs`, {
      params: this.paging(page, pageSize),
      withCredentials: true
    });
  }

  jobEvents(jobId: string) {
    return this.http.get<PrintJobEventResponse[]>(`${this.baseUrl}/print-jobs/${jobId}/events`, { withCredentials: true });
  }

  documents(page = 1, pageSize = 100) {
    return this.http.get<DocumentResponse[]>(`${this.baseUrl}/documents`, {
      params: this.paging(page, pageSize),
      withCredentials: true
    });
  }

  uploadDocument(file: File) {
    const form = new FormData();
    form.append('file', file, file.name);
    return this.http.post<DocumentResponse>(`${this.baseUrl}/documents`, form, { withCredentials: true });
  }

  deleteDocument(documentId: string) {
    return this.http.delete<void>(`${this.baseUrl}/documents/${documentId}`, { withCredentials: true });
  }

  private postWithCsrf<T>(endpoint: 'login' | 'register' | 'refresh' | 'logout', body: unknown, headers = new HttpHeaders()): Observable<T> {
    return this.http.get<CsrfResponse>(`${this.baseUrl}/auth/csrf`, { withCredentials: true }).pipe(
      switchMap(csrf => this.http.post<T>(`${this.baseUrl}/auth/${endpoint}`, body, {
        headers: headers.set(csrf.headerName, csrf.requestToken),
        withCredentials: true
      }))
    );
  }

  private paging(page: number, pageSize: number): HttpParams {
    return new HttpParams().set('page', page).set('pageSize', pageSize);
  }
}
