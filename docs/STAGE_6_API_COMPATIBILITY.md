# Stage 6 API Compatibility

| Admin feature | Backend endpoint | Request/response | Authorization |
|---|---|---|---|
| Login | `POST /api/v1/auth/login` | `LoginRequest` / `AuthResponse` | Anonymous |
| Registration | `POST /api/v1/auth/register` | `RegisterRequest` / `AuthResponse` | Anonymous |
| Current user | `GET /api/v1/auth/me` | No body / `CurrentUserResponse` | JWT |
| Organization | `GET/PATCH /api/v1/organizations/current` | Organization DTO | Organization membership |
| Members | `GET/POST/PATCH/DELETE /api/v1/organizations/current/members` | Membership DTO | Owner/Admin |
| Printers | `GET/POST/PATCH /api/v1/printers` and approve/reject/disable | Printer DTO | Organization membership/Admin mutations |
| Agents | `GET/POST /api/v1/agents` and approve/reject/revoke/rotate | Agent DTO | Admin |
| Documents | `GET/POST/DELETE /api/v1/documents` | Document DTO/multipart PDF | Organization membership |
| Print jobs | `GET/POST /api/v1/print-jobs`, cancel/events | PrintJob DTO | Organization membership |
| Audit logs | No listing endpoint found | N/A | Not exposed |

Audit log viewing is deferred until the Backend exposes a paginated audit listing contract.
