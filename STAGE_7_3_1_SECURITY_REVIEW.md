# Stage 7.3.1 - Security Review

## Scope and evidence

Reviewed the attempt-bound claim/event/completion flow, Agent authentication and heartbeat, printer synchronization, rate limiting, document storage path validation, migration, credential persistence, and package publication/provenance workflows. The public setup and Agent now reference the generic Windows credential package; the private Agent adapter retains its private lifecycle orchestration. Release builds passed locally with zero warnings and errors. Hosted Backend CI passed `35/35` unit tests and `55/55` PostgreSQL/HTTP tests.

The package's two hosted Windows runs were `50543819612` and `50544157438`. The first had 0/15 tests pass due to an invalid test-fixture parent ACL. The second had 14/15 pass; the remaining cross-process test held its own read session lock while launching a writer. The test was corrected locally in commit `263f7a6`, but not pushed or hosted-validated. Neither run reached LocalService native acceptance or package publication. Local MSTest execution remains blocked by Application Control (`0x800711C7`).

## Findings

| # | Severity | File | Lines | Vulnerability | Confidence |
|---|----------|------|-------|---------------|------------|
| 1 | 🟠 HIGH | `.github/workflows/windows-credential-store.yml` | 69 | The remote workflow still publishes on every package-branch push after acceptance, bypassing separate owner approval. Locally corrected in package commit `fba24dd`; not pushed or hosted-validated because another Windows run requires owner authorization. | 10/10 |
| 2 | 🟡 MEDIUM | `backend/src/DirectPrintCloud.Api/Services/DocumentStorageService.cs` | 14-20 | Case-insensitive string-prefix path validation could treat a case-variant sibling as inside the storage root on case-sensitive hosts. Replaced with platform-aware relative-path validation; the regression tests passed in hosted CI (`35/35` unit tests). | 9/10 |
| 3 | 🟡 MEDIUM | `scripts/testing/normalize-nuget-package.ps1` | 1-85 | NuGet package archives previously had build-time ZIP metadata, so identical source produced different package SHA-256 values. A normalizer and release-workflow step were added; two normalized local builds matched. Package workflow changes remain local and unhosted. | 10/10 |
| 4 | 🟠 HIGH | `packages/WindowsCredentialStore.Tests/WindowsCredentialFileStoreTests.cs` | 410-430 | The remote acceptance run's process-restart test held its verification session lock while launching a writer. Local commit `263f7a6` releases the session before the restart loop, but Windows tests and LocalService acceptance remain unverified. | 10/10 |

Finding 2 passed its hosted Linux regression tests. Finding 3 has local reproducibility evidence but its workflow change is not pushed. Finding 1 remains present on the remote package branch until the separately authorized source update is pushed. Finding 4 is an acceptance gap, not evidence that the production package permits concurrent access or exposes credentials.

## Security controls reviewed

- Attempt identity is bound to the current job, lease, Agent, and event/completion evidence; stale attempts are rejected by the server.
- Heartbeat and printer ownership are derived from the validated Agent credential.
- Printer discovery is not administrator approval and cannot assign organization or Agent ownership.
- Agent error responses use Problem Details with machine-readable codes.
- Agent rate limiting uses a per-client-IP fixed window. Forwarded client IP is honored only from configured `ForwardedHeaders:KnownProxies`.
- The package uses machine-scope DPAPI, explicit ACL verification, protected atomic files, and a cross-process-exclusive lock. The setup utility refuses to replace an existing enrollment credential.
- Document storage path containment is platform-aware and temporary streams are disposed on cancellation or verification failures.
- No secrets, enrollment codes, credential material, private lifecycle source, or private documents were included in public package files or reports.

## Decision

Security acceptance is **blocked** pending successful Windows runtime tests, LocalService native acceptance, and verification of the private Agent consumer. Backend PostgreSQL/HTTP acceptance passed. No package was published; package workflow changes remain local. No private Agent source was included in the Backend push scope. Public Backend changes are on the feature branch only; public `main` and private branches were not merged.
