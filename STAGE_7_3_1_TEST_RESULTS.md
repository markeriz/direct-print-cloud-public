# Stage 7.3.1 - Test Results

## Local builds and formatting

The following Release builds completed with 0 warnings and 0 errors:

- Backend API, unit tests, and integration tests (from the Stage 7.3.1 audit workspace).
- Shared credential package tests and probe.
- Private Agent solution using the locally packed package `1.0.0`.
- Public setup utility and Agent using the locally packed package `1.0.0`.

Package, private Agent, and public consumer targeted formatter checks passed. The repository-wide `git diff --check` in the already-dirty public-stage workspace reports trailing whitespace in existing staged changes, so that repository-wide result is not claimed as clean.

Commands executed for the local package/consumer verification:

- `dotnet restore packages\WindowsCredentialStore.Tests\WindowsCredentialStore.Tests.csproj --locked-mode`
- `dotnet build packages\WindowsCredentialStore.Tests\WindowsCredentialStore.Tests.csproj --configuration Release`
- `dotnet format packages\WindowsCredentialStore.Tests\WindowsCredentialStore.Tests.csproj --verify-no-changes --no-restore`
- `dotnet restore packages\WindowsCredentialStore.ServiceProbe\WindowsCredentialStore.ServiceProbe.csproj --locked-mode`
- `dotnet build packages\WindowsCredentialStore.ServiceProbe\WindowsCredentialStore.ServiceProbe.csproj --configuration Release --no-restore`
- `dotnet restore agent\DirectPrintCloud.Agent.slnx --locked-mode --source <local package feed>`
- `dotnet build agent\DirectPrintCloud.Agent.slnx --configuration Release --no-restore`
- Release builds of `agent\DirectPrintCloud.Agent.Setup\DirectPrintCloud.Agent.Setup.csproj` and `agent\DirectPrintCloud.Agent\DirectPrintCloud.Agent.csproj` after locked restore from the local package feed.

## Runtime test status

**Local package MSTest: Not executed.** Both local attempts were blocked before discovery/execution because Windows Application Control prevented loading the test assembly (`0x800711C7`). No local test method count is claimed as passed.

**Local Backend unit and PostgreSQL integration/HTTP tests: Not executed.** Previous local attempts were blocked before discovery by Application Control; local PostgreSQL and Docker were unavailable. Hosted validation subsequently passed as detailed below.

The package runtime command was `dotnet test packages\WindowsCredentialStore.Tests\WindowsCredentialStore.Tests.csproj --configuration Release --no-build --no-restore`; it was blocked locally before test discovery by Application Control. The previous Backend unit and integration test commands and environment evidence remain recorded in the historical test entries of `TEST_REPORT.md` in the controlled repository.

## Hosted Windows package acceptance

Two full hosted runs were used; this stage's two-run limit is exhausted.

| Run ID | Commit SHA | Runner / job | Results |
|---|---|---|---|
| `50543819612` | `abc41eef41f95fad5324939462da986e383877f2` | `windows-2022`, job `155957395822` | Build and restore passed. Package tests: 0 passed, 15 failed because each fixture used an existing parent directory whose ACL did not match the package's fail-closed policy. Native service stage and publication were skipped. TRX artifact `17332555451`. |
| `50544157438` | `9741dc58e100b53047a8f1d55ad8ab3a4238cf98` | `windows-2022`, job `155958443552` | Restore/build passed. Package tests: 14 passed, 1 failed. The crash/restart test retained its verification session's exclusive lock while starting a writer, causing a bounded timeout. Formatting, LocalService probe, native acceptance, and publication were skipped. TRX artifact `17331864749`. |

Run 2 TRX was downloaded from artifact `17331864749` (`windows-credential-store-trx`). The test-only lock-lifetime correction (`263f7a6`) was pushed to the package branch in `831ac58c808e1e31e44e1f6c4d992660690d53fe`; it builds and formats locally but has not been hosted-validated. The production package code was not changed in response to these two test failures.

Workflow URLs:

- Run 1: https://github.com/markeriz/direct-print-cloud-public/actions/runs/50543819612
- Run 2: https://github.com/markeriz/direct-print-cloud-public/actions/runs/50544157438

No LocalService native test, package-registry publication, or private Agent hosted acceptance exists. No hosted package provenance artifact or registry checksum exists. The hosted PostgreSQL and HTTP test results are recorded below.

## Contract and migration evidence

AttemptId, heartbeat, printer discovery, and migration changes compiled in Release and passed the hosted PostgreSQL/HTTP suite. See `STAGE_7_3_1_DATABASE_MIGRATION_REVIEW.md` for migration details.

## Final validation additions

- Locked restore of the Backend unit-test project passed.
- Release builds of the Backend unit tests, PostgreSQL integration tests, and API each passed with 0 warnings and 0 errors.
- Targeted `dotnet format --verify-no-changes --no-restore` checks for the modified unit and integration test files passed.
- The new document-storage tests cover trailing root separators, case-variant sibling path escape on case-sensitive filesystems, and handle release after cancellation. Their local run was blocked before test discovery by Application Control (`0x800711C7`).
- The PostgreSQL migration test exercises an isolated database upgrade, rollback, and re-upgrade; it passed in the hosted PostgreSQL workflow.
- Two normalized local package builds were byte-identical. Candidate SHA-256: `6912090324CAEB45034B9D88621871E5A084F27AE5F91BC5EFE940D6ED46A030` from package source commit `fba24dd7e61766d82a5bab15dee7d8f7b03f75f5`. This is not a published package hash.

## Hosted Backend CI

- Workflow: `CI`, run `50546508513` (workflow_dispatch), commit `8cd2077f5bfd678a890875cb4443d9757b9a8727`.
- Runner: `ubuntu-26.04`; PostgreSQL service: `postgres:18-alpine`.
- Jobs: Backend passed; PostgreSQL Integration passed; Admin Web passed; Configuration passed.
- Backend unit tests: `35/35` passed; TRX artifact `backend-unit-test-results`, ID `17333312323`.
- PostgreSQL integration and HTTP tests: `55/55` passed, 0 failed, 0 not executed; TRX artifact `backend-postgresql-integration-test-results`, ID `17333391338`.
- The isolated Stage 7.3.1 migration upgrade/rollback/re-upgrade test passed.
- Run URL: https://github.com/markeriz/direct-print-cloud-public/actions/runs/50546508513

The workflow performs locked restore before integration tests and now uses `dotnet test --no-restore` to prevent an implicit unlocked restore.

## Workspace and publication status

- Public contract workspace branch: `stage7.2-agent-enrollment-authentication`, commit `8cd2077f5bfd678a890875cb4443d9757b9a8727`; pushed to the feature branch only, not merged.
- Public package branch: `agent-credentials-package-v1`, latest remote commit `831ac58c808e1e31e44e1f6c4d992660690d53fe`. The test correction, deterministic archive normalization, and manual publication/trigger safeguards are pushed. No Windows workflow ran after the changes because the two-run budget was exhausted.
- The separate private acceptance workspace and its local adapter/lockfile changes were not modified or pushed; private branch names and commit identifiers are omitted from this public report.
- Public `main` and private remote branches were not merged or changed. The package was not published. The untracked Agent setup/workflow directory was preserved locally and excluded from the Backend push.
