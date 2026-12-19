# Agent API quick reference

Agents initiate all communications over HTTPS. Authenticated Agent requests use:

```http
X-Agent-Credential: <credential>
```

Job operations use the lease ID and the Backend-issued attempt ID returned from
`POST /api/v1/agent/jobs/claim`.

| Operation | Route | Attempt binding |
|---|---|---|
| Identity | `GET /api/v1/agent/identity` | Agent credential |
| Heartbeat | `POST /api/v1/agent/heartbeat` | Agent credential; 300-second expected interval, 900-second offline threshold by default |
| Claim | `POST /api/v1/agent/jobs/claim` | Returns `jobs[]`, each with `leaseId` and `attemptId` |
| Renew | `POST /api/v1/agent/jobs/{jobId}/renew` | JSON body has `leaseId` and `attemptId` |
| Download | `GET /api/v1/agent/jobs/{jobId}/document` | `X-Lease-Id` and `X-Attempt-Id` |
| Event | `POST /api/v1/agent/jobs/{jobId}/events` | JSON body has `attemptId`, status and correlation ID |
| Complete | `POST /api/v1/agent/jobs/{jobId}/complete` | JSON body has `attemptId`; correlation header is optional |
| Printer sync | `POST /api/v1/agent/printers/sync` | Organization and Agent are derived from the credential |

Attempt IDs are distinct from lease IDs and are validated server-side. Events bind their
idempotency key and payload digest to the job, lease, attempt, correlation ID and payload.
Safe lease expiry may return pre-submission work to the queue with a new attempt ID.
Expiry after `SUBMITTING` or `SUBMITTED_TO_SPOOLER` becomes `UNKNOWN`; it never creates
another physical submission automatically.

Printer discovery synchronizes stable local identifiers, availability, default status,
paper sizes and discoverable color/duplex/capabilities. Discovered printers remain
separate from administrator-approved printers. Agents cannot assign organizations or
approve printers.

Detailed request/response DTOs, headers, errors, compatibility behavior, and the complete
endpoint list are in [AGENT_API_CONTRACT.md](./AGENT_API_CONTRACT.md).

## Enrollment and administrator lifecycle

Administrators create enrollment codes with `POST /api/v1/agents/enrollment-codes`.
Agents redeem codes with anonymous `POST /api/v1/agents/enroll`. Codes are single-use
and short-lived; credentials are returned once.

Administrator lifecycle operations include:

- `GET /api/v1/agents` and `GET /api/v1/agents/{agentId}`
- `POST /api/v1/agents/{agentId}/approve`
- `POST /api/v1/agents/{agentId}/reject`
- `POST /api/v1/agents/{agentId}/disable`
- `POST /api/v1/agents/{agentId}/revoke`
- `POST /api/v1/agents/{agentId}/rotate-credentials`
