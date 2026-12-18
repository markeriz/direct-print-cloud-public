export interface AuthResponse {
  userId: string;
  organizationId: string;
  accessToken: string;
  accessTokenExpiresAtUtc: string;
}

export interface CsrfResponse {
  headerName: string;
  formFieldName: string;
  requestToken: string;
}

export interface OrganizationResponse {
  id: string;
  name: string;
  slug: string;
  isActive: boolean;
}

export interface PrinterResponse {
  id: string;
  name: string;
  description?: string;
  agentId?: string;
  externalPrinterIdentifier?: string;
  isActive: boolean;
  approvalStatus: string;
}

export interface AgentResponse {
  id: string;
  name: string;
  machineIdentifier: string;
  isActive: boolean;
  approvalStatus: string;
  credentialVersion: number;
  lastHeartbeatAtUtc?: string;
}

export interface PrintJobResponse {
  id: string;
  organizationId: string;
  documentId: string;
  printerId: string;
  status: string;
  copies: number;
  attemptCount: number;
  createdAtUtc: string;
  expiresAtUtc: string;
}

export interface DocumentResponse {
  id: string;
  originalFileName: string;
  contentType: string;
  fileSizeBytes: number;
  pageCount?: number;
  scanStatus: string;
  createdAtUtc: string;
}
