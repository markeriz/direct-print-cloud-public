# Stage 6 API Compatibility

| Admin feature | Backend endpoint | Request/response | Authorization |
|---|---|---|---|
| Login | `POST /api/v1/auth/login` | `LoginRequest` / `AuthResponse` | Anonymous |
| Registration | `POST /api/v1/auth/register` | `RegisterRequest` / `AuthResponse` | Anonymous |
| Current user | `GET /api/v1/auth/me` | No body / current-user DTO | JWT |
| Organization | `GET/PATCH /api/v1/organizations/current` | Organization DTO; PATCH updates name | Active membership for GET; Owner/Admin for PATCH |
| Members | `GET/POST /api/v1/organizations/current/members`; `PATCH/DELETE .../members/{membershipId}` | Paginated membership list; add existing user as Admin/User; update role/status; deactivate | Active membership for GET; Owner/Admin for mutations; POST rejects Owner |
| Printers | `GET /api/v1/printers`; `POST/PATCH`; `POST .../{printerId}/approve`, `/reject`, `/disable` | Paginated list and printer DTO | Active membership for GET; Owner/Admin for mutations |
| Agents | `GET /api/v1/agents`; enrollment-code create; approve/reject/revoke/rotate | Paginated list, Agent DTO and one-time secrets | Owner/Admin |
| Documents | `GET/POST /api/v1/documents`; `DELETE .../{documentId}` | Paginated list, validated multipart PDF upload, delete | Active membership |
| Print jobs | `GET /api/v1/print-jobs`; `GET .../{jobId}/events` | Paginated jobs and event history | Active membership |
| Audit logs | No listing endpoint found | N/A | Not exposed |

Role is not returned by `/auth/me` or the authentication response. The Admin
Web resolves it by finding the current user in the paginated current-members
list before showing protected navigation. The Backend remains authoritative.

The Backend provides no organization list/switch, invitation/account-creation,
audit-list, or print-job retry endpoint. List responses do not include a total
count or continuation token. Agent responses include last-heartbeat time but
not an online/offline verdict; printer responses include no availability
verdict. Print-job statuses do not prove physical paper output.
