# Agent API Contract

## Stage 7.3.1 contract version

Agent lifecycle and printing endpoints require HTTPS and the `X-Agent-Credential` header. The credential is resolved to the Agent and its organization on the server; request bodies cannot select an Agent, organization, printer approval, or ownership.

All JSON uses camel-case property names. Timestamps are server-generated UTC `DateTimeOffset` values. Errors use `application/problem+json` Problem Details; validation errors use `ValidationProblemDetails`. The `agent-auth` fixed-window policy permits 60 requests per minute per trusted client IP. `X-Forwarded-For` is honored only from configured `ForwardedHeaders:KnownProxies`; deployments behind a shared proxy must configure its address or use proxy-level rate limiting so unrelated Agents do not share one bucket.

| Method and route | Authentication and required headers | Request DTO/body | Response DTO/body | Errors and idempotency |
|---|---|---|---|---|
| `POST /api/v1/agents/enrollment-codes` | Owner/Admin browser session and CSRF policy | Empty | `CreateEnrollmentCodeResponse` (`id`, one-time `code`, `expiresAtUtc`) | `400`, `403`, `429`; code expires after 15 minutes and is single-use |
| `POST /api/v1/agents/enroll` | Anonymous; HTTPS required | `AgentEnrollRequest` (`code`, `name`, `machineIdentifier`) | `AgentEnrollResponse` (`agentId`, one-time `credential`) | `400` invalid input/code, `403` inactive organization, `409` expired/used code or duplicate machine; not replayable |
| `GET /api/v1/agents` | Owner/Admin browser session | Page query | `AgentResponse[]` | `403`; organization scoped |
| `GET /api/v1/agents/{agentId}` | Owner/Admin browser session | None | `AgentResponse` | `403`, `404`; organization scoped |
| `POST /api/v1/agents/{agentId}/approve` | Owner/Admin browser session | Empty | `AgentResponse` | `403`, `404`, `409` if revoked |
| `POST /api/v1/agents/{agentId}/reject` | Owner/Admin browser session | Empty | `AgentResponse` | `403`, `404` |
| `POST /api/v1/agents/{agentId}/disable` | Owner/Admin browser session | Empty | `AgentResponse` | `403`, `404`, `409` if revoked |
| `POST /api/v1/agents/{agentId}/revoke` | Owner/Admin browser session | Empty | `AgentResponse` | `403`, `404`; irreversible; new enrollment is required |
| `POST /api/v1/agents/{agentId}/rotate-credentials` | Owner/Admin browser session | Empty | `RotateAgentCredentialResponse` | `403`, `404`; new credential is returned once |
| `GET /api/v1/agent/identity` | Agent credential | None | `AgentIdentityResponse` | `401`, `429`; read-only |
| `POST /api/v1/agent/credentials/rotate` | Agent credential | Empty | `RotateAgentCredentialResponse` | `401`, `429`; serialized with database row lock; old credential becomes invalid on commit |
| `POST /api/v1/agent/heartbeat` | Agent credential | `AgentHeartbeatRequest` (`agentVersion`, nullable, max 100 chars) | `AgentHeartbeatResponse` (`agentId`, `organizationId`, `agentStatus`, `approvalStatus`, `serverTimeUtc`, `lastHeartbeatAtUtc`, `expectedHeartbeatIntervalSeconds`, `offlineThresholdSeconds`) | `400`, `401`, `429`; repeated heartbeat overwrites only the authenticated Agent's server timestamp/version, never credential state |
| `POST /api/v1/agent/jobs/claim` | Agent credential | Empty | `AgentJobClaimResponse` (`jobs`, zero or one `AgentJobClaimedResponse`) | `401`, `409`, `429`; each claim creates a new lease and globally unique attempt ID under PostgreSQL row lock; repeat claims are not idempotent |
| `POST /api/v1/agent/jobs/{jobId}/renew` | Agent credential | `RenewLeaseRequest` (`leaseId`, `attemptId`) | `RenewLeaseResponse` (`leaseExpiresAtUtc`) | `400`, `401`, `404`, `409`, `429`; same lease/attempt only, and only before `SUBMITTING` |
| `GET /api/v1/agent/jobs/{jobId}/document` | Agent credential; `X-Lease-Id`; `X-Attempt-Id` | Empty | Verified PDF byte stream with `X-Document-Sha256`, `X-Document-Length`, and `Content-Type` | `400`, `401`, `404`, `409`, `429`, `500`; no retry may change job or attempt identity |
| `POST /api/v1/agent/jobs/{jobId}/events` | Agent credential; `X-Lease-Id`; optional `X-Correlation-Id` (otherwise body value) | `AgentEventRequest` (`attemptId`, `status`, nullable `correlationId`) | `204` for first accepted transition; `200` for identical replay | `400`, `401`, `404`, `409`, `429`; replay requires same job, Agent, lease, attempt, correlation, status, and canonical payload |
| `POST /api/v1/agent/jobs/{jobId}/complete` | Agent credential; `X-Lease-Id`; optional `X-Correlation-Id` | `AgentCompletionRequest` (`attemptId`) | `204` for first completion; `200` for identical replay | `400`, `401`, `404`, `409`, `429`; completion is bound to the current job/lease/attempt and correlation |
| `POST /api/v1/agent/printers/sync` | Agent credential | `PrinterDiscoverySyncRequest` (`printers`) | `PrinterDiscoverySyncResponse` | `400`, `401`, `429`; upsert key is authenticated organization + Agent + stable system identifier |

### Heartbeat policy

Defaults are an expected interval of 300 seconds and an offline threshold of 900 seconds. Both are configurable in `AgentHeartbeat` settings; the server rejects invalid settings at startup. The Backend timestamps accepted heartbeats using UTC server time. A delayed but authenticated heartbeat is accepted and restores the Agent to `Online`; admin responses derive `Online`, `Offline`, or `NeverSeen` from `LastHeartbeatAtUtc` and the configured threshold. A rejected `401`/`403` heartbeat does not update last-seen data or credentials. A `429` response must be retried with bounded backoff and jitter; it does not authorize job work.

### Printer discovery DTO

Each `PrinterDiscoveryItem` contains `systemIdentifier`, `displayName`, nullable `driverName`/`connectionType`, `available`, `isDefault`, nullable `supportsColor`/`supportsDuplex`, optional `paperSizes[]` and `capabilities[]`. The legacy `capabilitiesJson` field remains accepted for compatibility and must contain valid JSON within the size limit. Unknown capability values mean “not discovered,” not “unsupported.”

The Backend derives `AgentId` and `OrganizationId` from the authenticated credential. It does not create, approve, enable, or reassign an administrator-managed `Printer` from discovery. Omitted discoveries become unavailable; the same stable ID reappearing updates the existing discovery row. Printer discovery availability remains separate from administrator approval and Agent connectivity.

### Attempt identity and migration compatibility

`AttemptId` is generated by the Backend at claim time, persisted on the job alongside the lease, and attached to the claim event. Every renew, document download, event and completion operation must present the current attempt ID. Event/completion payload hashes use identity version `directprintcloud-event-v2`, which adds the attempt ID to the previous organization/Agent/job/lease/correlation identity.

This is a deliberate contract break for older polling clients: claim responses now always contain a `jobs` array; event and completion bodies require `attemptId`; renew requires both `leaseId` and `attemptId`; document download requires `X-Attempt-Id`. Older requests lacking an attempt ID are rejected rather than inferred. Events created by the previous identity version are not replayed as v2. Existing in-flight jobs migrated without an attempt ID are not accepted from old workers: safe pre-submission leases follow normal expiry/requeue, while `SUBMITTING`/`SUBMITTED_TO_SPOOLER` expiry remains `UNKNOWN` and is never automatically resubmitted. Deploy the Backend and compatible Agent contract together; the private Agent HTTP workflow is not part of this stage.

## Authentication (previous implementation notes)

Agent requests use `X-Agent-Credential`. The Backend hashes the credential and validates the Agent as active, approved and associated with an active organization.

## Lease rules

Claimed jobs receive a 10-minute lease. New lease-owned operations require:

- The same organization
- The assigned Agent
- The exact lease ID
- The current attempt ID
- An unexpired lease for new state changes and document streaming

An identical, already-accepted event or completion replay may be acknowledged after lease expiry only while the same attempt and lease are still stored on the job; it cannot change state. Expired or reassigned jobs reject new lease operations with conflict responses.

## Printer synchronization

`POST /api/v1/agent/printers/sync` accepts an array of discovered printers. Each printer requires a stable `systemIdentifier`, display name and availability state. Repeated synchronization is idempotent. Omitted previously discovered printers are marked unavailable. Manual printer configuration is not overwritten by discovery records.

## Document integrity

Document download responses include:

- `X-Document-Sha256`
- `X-Document-Length`
- The persisted document content type

Agents must verify the content type, exact byte length and SHA-256 before printing.
The Backend returns the same opened stream that was verified against persisted length and
SHA-256. If the stored file is changed or deleted before the verified stream is opened,
the download is rejected. A lease expiration after streaming begins is outside the
server's ability to revoke bytes already sent.

## Event identity

New events use identity version `directprintcloud-event-v2`. The canonical digest includes
organization, Agent, job, lease, attempt, correlation ID, event status and canonical payload.
Legacy events whose original lease/payload cannot be proven are not replayed successfully
and return an explicit legacy identity conflict.

## State and recovery

Permitted downstream states are `DOWNLOADING`, `PREPARED`, `SUBMITTING`, `SUBMITTED_TO_SPOOLER`, `SPOOLER_COMPLETED`, `FAILED`, `UNKNOWN`, `CANCELLED` and `EXPIRED`.

Expired `CLAIMED`, `DOWNLOADING` and `PREPARED` leases may be requeued safely. Expired `SUBMITTING` or `SUBMITTED_TO_SPOOLER` leases become `UNKNOWN`; they are never automatically resubmitted.

Cancellation is not guaranteed after `SUBMITTING` or `SUBMITTED_TO_SPOOLER`. Physical printing is not represented as exactly once.
