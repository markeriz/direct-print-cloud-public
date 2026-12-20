# Stage 7.3.1 - Database Migration Review

## Migration

Added `backend/src/DirectPrintCloud.Infrastructure/Persistence/Migrations/20261219010000_Stage731AgentContracts.cs`.

It adds:

- Nullable `print_jobs.ActiveAttemptId` (`uuid`).
- Nullable `print_job_events.AttemptId` (`uuid`).
- Nullable `agents.AgentVersion` (`varchar(100)`).
- `printer_discovery.IsDefault` (`boolean`, default false).
- Nullable `printer_discovery.PaperSizesJson` (`text`).
- Nullable `printer_discovery.SupportsColor` and `SupportsDuplex` (`boolean`).
- A unique filtered index on non-null `print_jobs.ActiveAttemptId`.
- An index on `print_job_events(PrintJobId, AttemptId)`.

The down migration removes the indexes and added columns. Existing jobs and event rows remain valid because new attempt fields are nullable; old jobs cannot masquerade as attempt-bound claims. Safe pre-submission work follows normal expiry/requeue. Ambiguous submissions remain `UNKNOWN`.

## Review status

The migration compiles as part of the Release build. The repository has no checked-in EF model snapshot in the migration directory. A new PostgreSQL integration test creates a unique isolated database, migrates it to `20261219000000_Stage71ContractHardening`, upgrades to the current migration, verifies the attempt column and migration history, rolls back to the predecessor, verifies removal, reapplies the current schema, and drops the test database.

The migration test and existing PostgreSQL/HTTP suite passed in workflow `50546508513` on commit `8cd2077f5bfd678a890875cb4443d9757b9a8727`, runner `ubuntu-26.04`, using the isolated `postgres:18-alpine` service. Integration results: `55/55` passed, 0 failed, 0 not executed. The test `Stage731Migration_UpgradesAndRollsBackIsolatedDatabase` passed, including upgrade, rollback, re-upgrade, and database cleanup.

## Environment evidence

- Docker CLI was present (`29.10.1`) but could not connect to `npipe:////./pipe/dockerDesktopLinuxEngine`; the Docker daemon was unavailable.
- `127.0.0.1:5432` was not accepting connections.
- No local PostgreSQL service was found.
- Run URL: https://github.com/markeriz/direct-print-cloud-public/actions/runs/50546508513
- PostgreSQL TRX artifact: `backend-postgresql-integration-test-results`, artifact ID `17333391338`.

The migration and HTTP acceptance criteria for this stage passed in the hosted PostgreSQL environment. The separate Windows DPAPI/ACL acceptance gate remains outstanding.
