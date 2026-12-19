# Stage 7.3.1 - Heartbeat Contract

## Request and response

`POST /api/v1/agent/heartbeat` uses `X-Agent-Credential` over HTTPS.

- Request: `AgentHeartbeatRequest`, with nullable `agentVersion` (maximum 100 characters).
- Response: `AgentHeartbeatResponse`, containing server-resolved Agent and organization IDs, approval status, online status, server UTC time, last heartbeat UTC time, expected interval, and offline threshold.
- The request cannot name or change the Agent or organization. The credential must resolve to an active, approved Agent in an active organization.
- A rejected authentication or validation request does not update heartbeat or credential state.

## Policy

Defaults are 300 seconds between expected heartbeats and a 900-second offline threshold. `AgentHeartbeat` configuration can change both; startup validation requires an expected interval from 30 to 3600 seconds and an offline threshold no shorter than that interval and no longer than 86400 seconds.

The Backend uses its own UTC time for `LastHeartbeatAtUtc`. Admin Agent responses derive `Online`, `Offline`, or `NeverSeen` from the saved server timestamp. A delayed but otherwise valid heartbeat is accepted. `429` responses do not authorize work and should be retried with bounded backoff and jitter.

Agent-authenticated endpoints use a 60-requests/minute fixed-window limiter partitioned by trusted client IP. `X-Forwarded-For` is accepted only from configured `ForwardedHeaders:KnownProxies`; deployments behind shared proxies must configure the proxy address or provide proxy-level rate limiting.

## Tests and evidence

Added unit coverage validates defaults, invalid configuration, and status thresholds. Added HTTP integration coverage verifies the authenticated identity and organization, server-generated timestamp/policy, and that another organization is not modified. The hosted Linux CI run passed the Backend unit suite (`35/35`) and PostgreSQL/HTTP integration suite (`55/55`) at commit `8cd2077f5bfd678a890875cb4443d9757b9a8727`.

The CI job used a fresh PostgreSQL 18 service container. The workflow run is `50546508513`; artifacts are `backend-unit-test-results` (`17333312323`) and `backend-postgresql-integration-test-results` (`17333391338`).

## Status

Contract code and documentation are committed in `8cd2077f5bfd678a890875cb4443d9757b9a8727`. HTTP behavior passed in the hosted PostgreSQL/HTTP suite (`55/55`) in workflow `50546508513`; no private Agent or public-main change was made.
