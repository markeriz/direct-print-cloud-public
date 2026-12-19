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

That migration test and the existing PostgreSQL/HTTP suite have **not yet executed**. Local PostgreSQL and Docker are unavailable; one isolated hosted PostgreSQL workflow is authorized and pending.

## Environment evidence

- Docker CLI was present (`29.10.1`) but could not connect to `npipe:////./pipe/dockerDesktopLinuxEngine`; the Docker daemon was unavailable.
- `127.0.0.1:5432` was not accepting connections.
- No local PostgreSQL service was found.
- The hosted PostgreSQL workflow has not yet been started; no run ID or database artifact exists.

Database migration acceptance remains blocked and must run against PostgreSQL before deployment.
