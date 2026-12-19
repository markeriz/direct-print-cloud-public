# Stage 7.3.1-W — Windows Native Acceptance

## Final status

**CHANGES REQUIRED — WINDOWS SECURITY DEFECTS REMAIN**

Package tests and build checks passed on hosted Windows, but the LocalService acceptance harness did not complete successfully. No successful LocalService DPAPI, ACL-readback, or unauthorized-access evidence was produced. The two-run hosted limit has been reached; no further acceptance run was started.

## Scope and source

- Repository: `markeriz/direct-print-cloud-public`
- Branch: `agent-credentials-package-v1`
- Package: `DirectPrintCloud.WindowsCredentialStore` version `1.0.0`
- Final code commit: `4efb188f2ae72973b78310c0c97a3026511b89b0`
- Previous implementation commit: `1b69da034631a82138237c9ba164e3d74959df69`
- Hosted runner image: Windows Server 2022 (`win22`), image version `20261213.394.1`
- Publication: not performed. Both authorized manual runs explicitly used `publish=false`; the publish job was skipped.

## Hosted runs

| Run | Source SHA | Result | Evidence |
|---|---|---|---|
| [50548725646](https://github.com/markeriz/direct-print-cloud-public/actions/runs/50548725646) | `1b69da034631a82138237c9ba164e3d74959df69` | Native step failed. All 18 package tests and three repeated cross-process restart tests passed. The harness cleanup raised an unsupported `Select-Object -Reverse` parameter error, preventing native evidence from being written. Publish job skipped. | Job `155972712069`; artifact `windows-credential-store-results`. |
| [50549001392](https://github.com/markeriz/direct-print-cloud-public/actions/runs/50549001392) | `4efb188f2ae72973b78310c0c97a3026511b89b0` | Native step failed with `UnauthorizedAccessException`. Evidence records that DPAPI and ACL verification never started and that test-root cleanup failed. All 18 package tests and three repeated cross-process restart tests passed. Publish job skipped. | Job `155973597529`; artifact `windows-credential-store-results`. |

The earlier PR run [50547549395](https://github.com/markeriz/direct-print-cloud-public/actions/runs/50547549395) on baseline `831ac58c808e1e31e44e1f6c4d992660690d53fe` was also a failure and is not one of the two new runs authorized for this effort.

## Local validation

Passed:

- Locked restore for the library, tests, and service probe.
- Release builds for tests and service probe: zero warnings and zero errors.
- `dotnet format --verify-no-changes` for tests and service probe.
- PowerShell parser validation for acceptance and package-normalization scripts.
- Two normalized local package builds matched: SHA-256 `A7539F70E769D2C68D0EAD8BC3C06F1C9F08B78ABCF769884D3B5E0A56EDE77A`.

Not executed locally:

- MSTest execution was blocked by Windows Application Control when the test DLL was launched (`0x800711C7`). The recorded TRX was preserved; no policy bypass was attempted.
- Local interactive-administrator execution would not substitute for LocalService acceptance.

## Remaining blockers

1. The final hosted run's `UnauthorizedAccessException` is not sufficiently localized by the evidence. `failureType` was recorded, but no exception message or service snapshot was produced.
2. The final native evidence has an empty service list and empty ACL readback. It reports `firstStartWriteRead`, `serviceRestartRead`, and `ciphertextAtRest` as `NotStarted`.
3. `testRootRemoved=false` with cleanup error `Test root cleanup failed (UnauthorizedAccessException)`. The hosted runner's later disposal is not treated as verified acceptance cleanup.
4. LocalService DPAPI, actual ACLs, NetworkService denial, interrupted service persistence, and native restart remain unverified.

No package was published, no release or tag was created, and no public application branch was modified. Do not start Stage 7.3.2 until the owner reviews these blockers and authorizes additional acceptance work.
