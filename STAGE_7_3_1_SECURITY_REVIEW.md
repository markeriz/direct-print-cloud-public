# Stage 7.3.1 - Security Review

## Scope and evidence

Reviewed the attempt-bound claim/event/completion flow, Agent authentication and heartbeat, printer synchronization, rate limiting, document storage path validation, migration, credential persistence, and package publication/provenance workflows. The public setup and Agent now reference the generic Windows credential package; the private Agent adapter retains its private lifecycle orchestration. Release builds passed locally with zero warnings and errors. Hosted Backend CI passed `35/35` unit tests and `55/55` PostgreSQL/HTTP tests.

The package's two hosted Windows runs were `50543819612` and `50544157438`. The first had 0/15 tests pass due to an invalid test-fixture parent ACL. The second had 14/15 pass; the remaining cross-process test held its own read session lock while launching a writer. The test correction and workflow safeguards have since been pushed in package commit `831ac58c808e1e31e44e1f6c4d992660690d53fe`, but have not been hosted-validated. Neither run reached LocalService native acceptance or package publication. Local MSTest execution remains blocked by Application Control (`0x800711C7`).

## Findings

| # | Severity | File | Lines | Vulnerability | Confidence |
|---|----------|------|-------|---------------|------------|
| 1 | 🟠 HIGH | `.github/workflows/windows-credential-store.yml` | 4-7, 67-70 | The prior workflow ran acceptance on package-branch pushes and could publish automatically after acceptance. The push trigger was removed and publication now requires an explicit manual dispatch input; this fix is pushed in `831ac58c808e1e31e44e1f6c4d992660690d53fe`. No package was published; the workflow change has not been hosted-validated. | 10/10 |
| 2 | 🟡 MEDIUM | `backend/src/DirectPrintCloud.Api/Services/DocumentStorageService.cs` | 14-20 | Case-insensitive string-prefix path validation could treat a case-variant sibling as inside the storage root on case-sensitive hosts. Replaced with platform-aware relative-path validation; the regression tests passed in hosted CI (`35/35` unit tests). | 9/10 |
| 3 | 🟡 MEDIUM | `scripts/testing/normalize-nuget-package.ps1` | 1-85 | NuGet package archives previously had build-time ZIP metadata, so identical source produced different package SHA-256 values. The normalizer and release-workflow step are pushed; two normalized local builds matched, but no Windows package/publishing run validated the change. | 10/10 |
| 4 | 🟠 HIGH | `packages/WindowsCredentialStore.Tests/WindowsCredentialFileStoreTests.cs` | 410-430 | The prior acceptance run's process-restart test held its verification session lock while launching a writer. The correction releases the session before the restart loop and is pushed, but Windows tests and LocalService acceptance remain unverified under the exhausted run budget. | 10/10 |

Finding 2 passed its hosted Linux regression tests. Findings 1 and 3 have code changes pushed, but the workflow and package remain unhosted after those changes. Finding 4's test correction is pushed; the missing Windows run is an acceptance gap, not evidence that the production package permits concurrent access or exposes credentials.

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

Security acceptance is **blocked** pending successful Windows runtime tests, LocalService native acceptance, and verification of the private Agent consumer. Backend PostgreSQL/HTTP acceptance passed. Package workflow safeguards are pushed, but not Windows-validated; no package was published. No private Agent source was included in the Backend or package pushes. Public `main` and private branches were not merged.
