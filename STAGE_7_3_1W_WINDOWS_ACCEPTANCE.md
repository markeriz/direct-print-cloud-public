# Stage 7.3.1-W — Windows Native Acceptance

## Final status

**CHANGES REQUIRED — WINDOWS SECURITY DEFECTS REMAIN**

Package tests and build checks passed on hosted Windows, but the LocalService acceptance harness did not complete successfully. Follow-up analysis reproduced and fixed an ACL-inheritance defect in the harness, but the corrected code has not been run on hosted Windows because the two-run limit is exhausted. No successful LocalService DPAPI or package-ACL acceptance evidence was produced.

## Scope and source

- Repository: `markeriz/direct-print-cloud-public`
- Branch: `agent-credentials-package-v1`
- Package: `DirectPrintCloud.WindowsCredentialStore` version `1.0.0`
- Latest code commit: `8781dcbe5f6223e45483460451c9c8d5703b464b` (harness correction; not hosted-validated)
- Final hosted-test commit: `4efb188f2ae72973b78310c0c97a3026511b89b0`
- Previous implementation commit: `1b69da034631a82138237c9ba164e3d74959df69`
- Hosted runner image: Windows Server 2022 (`win22`), image version `20261213.394.1`
- Publication: not performed. Both authorized manual runs explicitly used `publish=false`; the publish job was skipped.

## Hosted runs

| Run | Source SHA | Result | Evidence |
|---|---|---|---|
| [50548725646](https://github.com/markeriz/direct-print-cloud-public/actions/runs/50548725646) | `1b69da034631a82138237c9ba164e3d74959df69` | Native step failed. All 18 package tests and three repeated cross-process restart tests passed. The harness cleanup raised an unsupported `Select-Object -Reverse` parameter error, preventing native evidence from being written. Publish job skipped. | Job `155972712069`; artifact `windows-credential-store-results`. |
| [50549001392](https://github.com/markeriz/direct-print-cloud-public/actions/runs/50549001392) | `4efb188f2ae72973b78310c0c97a3026511b89b0` | Native step failed with `UnauthorizedAccessException`. Evidence records that DPAPI and ACL verification never started and that test-root cleanup failed. All 18 package tests and three repeated cross-process restart tests passed. Publish job skipped. | Job `155973597529`; artifact `windows-credential-store-results`. |

The earlier PR run [50547549395](https://github.com/markeriz/direct-print-cloud-public/actions/runs/50547549395) on baseline `831ac58c808e1e31e44e1f6c4d992660690d53fe` was also a failure and is not one of the two new runs authorized for this effort.

## Follow-up root cause and remediation

The final hosted evidence recorded `UnauthorizedAccessException`, an empty package ACL readback, and failed test-root cleanup. Local reproduction of the same harness setup found that recursively applying `/inheritance:r` and directory-inheritable ACEs with `icacls /T` to an already-created result file left that file with a protected empty DACL (`D:PAI`). This made the result file inaccessible and also impeded root cleanup. Applying the same recursive ACL operation to the copied probe could likewise leave its files without usable inherited access.

Commit `8781dcbe5f6223e45483460451c9c8d5703b464b` now protects the empty harness directories first, copies/creates children afterward so they inherit the intended permissions, records failure stage/message and harness ACL readback, omits the empty SCM password argument, and grants the test runner cleanup access only after the test services are stopped. This is a locally reproduced harness cause; the hosted run did not capture its ACLs directly, so the final hosted failure is not considered resolved until the corrected commit is run.

A local probe after this correction confirmed inherited LocalService access on the service result file and probe executable and successful cleanup. The probe service then failed to start because local Windows Application Control blocked `WindowsCredentialStore.ServiceProbe.dll` (`0x800711C7`, Code Integrity events 3077/3033; SCM 7009). No policy was changed or bypassed, and no LocalService credential operation ran.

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

1. The corrected harness commit has not received hosted validation; no more than two hosted runs were authorized and both have been used.
2. The last hosted native evidence has an empty package ACL readback and reports `firstStartWriteRead`, `serviceRestartRead`, and `ciphertextAtRest` as `NotStarted`.
3. The last hosted run did not remove the test root. The corrected local harness cleaned its root, but this is not hosted cleanup evidence.
4. LocalService DPAPI, actual package ACLs, NetworkService denial, interrupted service persistence, and native restart remain unverified.

No package was published, no release or tag was created, and no public application branch was modified. Do not start Stage 7.3.2 until the owner reviews these blockers and authorizes additional acceptance work.
