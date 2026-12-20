export interface AuthResponse {
  userId: string;
  organizationId: string;
  accessToken: string;
  accessTokenExpiresAtUtc: string;
}

export type OrganizationRole = 'Owner' | 'Admin' | 'User';
export type AddMemberRole = Exclude<OrganizationRole, 'Owner'>;

export interface MembershipResponse {
  id: string;
  userId: string;
  email: string;
  displayName: string;
  role: OrganizationRole;
  isActive: boolean;
}

export interface AddMemberRequest {
  email: string;
  role: AddMemberRole;
}

export interface UpdateMemberRequest {
  role: OrganizationRole;
  isActive: boolean;
}

export interface CsrfResponse {
  headerName: string;
  formFieldName: string;
  requestToken: string;
}

export interface CreateEnrollmentCodeResponse {
  id: string;
  code: string;
  expiresAtUtc: string;
}

export interface RotateAgentCredentialResponse {
  agentId: string;
  credential: string;
}

export interface PrintJobEventResponse {
  id: string;
  previousStatus: string | null;
  newStatus: string;
  eventType: string;
  actorType: string;
  correlationId: string;
  createdAtUtc: string;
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

export interface CreatePrinterRequest {
  name: string;
  description: string | null;
  agentId: string | null;
  externalPrinterIdentifier: string | null;
}

export interface UpdatePrinterRequest extends CreatePrinterRequest {
  isActive: boolean;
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
