# Stage 7.3.1 - Final Readiness

## Final decision

**BLOCKED — REQUIRED DATABASE OR WINDOWS VALIDATION UNAVAILABLE**

Database acceptance is complete. Windows DPAPI/ACL acceptance remains blocked because the two-run Stage 7.3.1 hosted Windows budget is exhausted and the latest run did not reach LocalService acceptance.

## Implemented and reviewed

- Added Backend-generated `AttemptId` binding to claims, leases, events, and completion reports; added the v2 event identity and schema migration.
- Added heartbeat DTOs, persisted Agent version/last-seen tracking, configurable interval/offline defaults, and server-derived response status.
- Added typed printer-discovery capabilities with authenticated organization/Agent ownership, idempotent upsert, removal, and reappearance behavior.
- Documented endpoint routes, auth, headers, DTOs, errors, idempotency, compatibility, heartbeat defaults, and printer ownership.
- Standardized Agent polling error responses as Problem Details and changed Agent rate limiting to a fixed window per client IP, trusting forwarded addresses only from configured proxies.
- Hardened document path containment using platform-aware relative paths and guaranteed stream disposal on cancellation and verification failures.
- Added PostgreSQL migration upgrade/rollback/re-upgrade coverage using an isolated temporary database.
- Corrected the PostgreSQL CI test command to use `--no-restore` after locked restore.
- Added a package archive normalizer, made publication require a manual workflow dispatch with an explicit publish input, and removed the package branch push trigger to avoid an unbudgeted full Windows run. These changes are pushed on the package feature branch; the package was not published.

## Validation evidence and blockers

- Backend API, unit-test, and integration-test Release builds: passed, 0 warnings/errors. Focused formatting checks passed.
- Hosted Backend CI run `50546508513`, commit `8cd2077f5bfd678a890875cb4443d9757b9a8727`, runner `ubuntu-26.04`, PostgreSQL service `postgres:18-alpine`: all four jobs passed.
- Backend unit tests: `35/35` passed. TRX artifact `backend-unit-test-results`, ID `17333312323`.
- PostgreSQL integration and HTTP tests: `55/55` passed, 0 failed, 0 not executed. The Stage 7.3.1 isolated migration upgrade/rollback/re-upgrade test passed. TRX artifact `backend-postgresql-integration-test-results`, ID `17333391338`.
- Admin Web and Configuration jobs passed. Workflow URL: https://github.com/markeriz/direct-print-cloud-public/actions/runs/50546508513
- Local package and Backend MSTest runtime execution remains blocked before discovery by Windows Application Control (`0x800711C7`).
- Hosted Windows runs `50543819612` and `50544157438`: both failed. Run 1 had 0/15 package tests pass because test fixtures used an insecure existing parent. Run 2 had 14/15 pass; the remaining process-restart test held its own read session lock while launching a writer. The test fix is pushed in package commit `263f7a6` but has not been hosted-validated.
- The hosted LocalService DPAPI/ACL step was skipped in both runs. The package publication job was skipped; no hosted package provenance artifact or registry checksum exists.
- The two-run hosted Windows validation budget has been exhausted. No claim is made that native Windows service, DPAPI, or ACL acceptance passed.

## Migration review

Migration `20261219010000_Stage731AgentContracts.cs` adds nullable active attempt/event attempt IDs, AgentVersion, printer discovery default/paper-size/color/duplex fields, and indexes for active attempt uniqueness and event lookup. Its down migration removes those additions. The isolated PostgreSQL integration test verified migration history and the `ActiveAttemptId` column through upgrade, rollback, and re-upgrade; it passed in run `50546508513`.

## Git, package, and publication state

- Backend workspace: branch `stage7.2-agent-enrollment-authentication`, implementation commit `8cd2077f5bfd678a890875cb4443d9757b9a8727`, pushed to that feature branch for CI only. No PR was created or merged; public `main` is unchanged. The only remaining workspace change is untracked local `agent/` setup/workflow source, intentionally excluded from the push.
- Package workspace: branch `agent-credentials-package-v1` is at `831ac58c808e1e31e44e1f6c4d992660690d53fe`. The test correction, deterministic archive normalization, and workflow publication/trigger safeguards are pushed. Package publication is manual and separately gated; package `1.0.0` was not published. Two normalized local builds matched SHA-256 `6912090324CAEB45034B9D88621871E5A084F27AE5F91BC5EFE940D6ED46A030`; this is only a candidate hash, not a registry checksum, and consumer lockfiles were not changed to it.
- The package workflow has not been rerun after these changes because the two-run Windows validation budget is exhausted. No package was published.
- The separate private Agent workspace and its existing local package adapter, references, NuGet source, workflow, and lockfile changes were not modified or pushed. Private branch names and commit identifiers are intentionally omitted from this public report.
- No private Agent lifecycle source was included in the Backend push. No merge, release, installer, deployment, or package publication occurred.

## Remaining work / next action

Stop for owner review. The Stage 7.3.1 Windows-run budget is exhausted, and native DPAPI/ACL/LocalService acceptance remains outstanding. Do not dispatch package publication. Schedule any further Windows acceptance under a separately authorized validation stage; only after acceptance should package publication be considered, followed by consumer lockfile updates from the exact published artifact and private Agent acceptance. Do not start Stage 7.3.2 before these gates pass.

The controlling roadmap files are not present in this Backend workspace, so phase status was not changed or inferred. Stage 7.3.1 work does not authorize advancement to Stage 7.3.2.
