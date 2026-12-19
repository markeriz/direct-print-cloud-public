# Stage 7.3.1 - Attempt Identity Contract

## Result

Backend attempt identity is implemented in the public-stage audit workspace. It is not committed, pushed, or deployed. The private acceptance branch remains unchanged.

## Contract

- `POST /api/v1/agent/jobs/claim` creates a new lease ID and a distinct Backend-generated attempt ID for each successful claim.
- `PrintJob.ActiveAttemptId` stores the current attempt with its lease and assigned Agent. A filtered unique database index prevents the same non-null attempt ID from being active on multiple jobs.
- The claim event also records the attempt ID.
- Renew, document download, event reporting, and completion require the current attempt ID and matching lease/Agent ownership.
- New event identity is `directprintcloud-event-v2`; the digest includes organization, Agent, job, lease, attempt, correlation ID, event status, and canonical payload.
- Identical accepted event/completion retries are acknowledged while the same attempt and lease remain attached to the job. A stale attempt, unrelated Agent, or mismatched lease is rejected.
- Safe expiry before `SUBMITTING` clears the attempt and lease before requeue. Expiry after `SUBMITTING` or `SUBMITTED_TO_SPOOLER` becomes `UNKNOWN` and does not create another physical attempt.

## Compatibility and migration

This changes the polling contract. Claims now return an `AgentJobClaimResponse` containing `jobs`; renew requires both `leaseId` and `attemptId`; document download requires `X-Attempt-Id`; event and completion DTOs require `attemptId`. Older requests are rejected rather than assigned an inferred attempt. The rollout behavior and v2 event identity are documented in `docs/AGENT_API_CONTRACT.md`.

Migration `20261219010000_Stage731AgentContracts` adds nullable active/event attempt IDs and a unique filtered index for active attempts. Pre-migration rows receive null attempt IDs. No database was available to verify applying the migration or exercise concurrent claims.

## Tests and evidence

Added/updated unit and PostgreSQL test cases cover claim attempt persistence, attempt changes after safe requeue, stale-attempt rejection, correlation replay, completion replay, and concurrent claims. These tests compiled but did not execute: MSTest assembly loading was blocked by Windows Application Control (`0x800711C7`), and PostgreSQL was unavailable.

Release builds for the API, unit tests, and integration tests passed with 0 warnings and 0 errors. No hosted run or workflow artifact exists for these uncommitted changes.

The final review also hardened document path containment to use platform-aware relative paths and added regression cases for trailing root separators, case-variant sibling traversal on case-sensitive filesystems, and stream disposal after cancellation. These compile; hosted Linux test execution is pending.

## Baseline

- Public-stage workspace branch: `stage7.2-agent-enrollment-authentication`
- Public-stage workspace HEAD: `9d5f5d0541cf03e0fe5c7d311294b6fba6e85e3a`
- Private acceptance branch HEAD, left unchanged: `30ecc09dabc55cf5dcfbbf0cba4e481e09fd0042`
- Implementation commit: none
