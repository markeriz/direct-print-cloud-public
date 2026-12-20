# Stage 7.3.1 - Initial Credential ACL Remediation

## Status

**Implementation is present, but security acceptance is blocked.** The original setup ACL gap is addressed in the local public-stage integration and a versioned generic persistence package. The package's hosted Windows suite did not complete successfully, so the ACL and DPAPI behavior is not accepted and the package was not published.

## Verified defect and scope boundary

The original setup utility wrote a machine-DPAPI enrollment credential directly without applying or verifying a restrictive ACL. The public setup and Agent now use `DirectPrintCloud.WindowsCredentialStore` version `1.0.0`. The private Agent has a thin adapter around the same package; its enrollment, rotation, revocation, transaction markers, and recovery policy remain in private lifecycle code.

The package contains generic persistence only: LocalMachine DPAPI, explicit ACL verification, an exclusive cross-process file-handle lock, atomic protected writes, recovery, and typed failures. It contains no Agent lifecycle, enrollment, backend integration, or credential schema. It does not duplicate the private lifecycle implementation.

## ACL and storage behavior

- The configured data directory and its dedicated parent must have protected explicit ACLs for the configured service SID, LocalSystem, and Builtin Administrators. Existing insecure directories fail closed rather than having their ACLs silently replaced.
- Managed files are created with explicit ACLs, DPAPI-protected before disk writes, flushed, read back, and verified before replacement is considered complete.
- The setup path refuses to replace an existing credential, zeros the temporary enrollment byte buffer, and reports storage errors without logging credential material.
- A persistent lock file is opened with `FileShare.None`; process exit releases the OS handle. The lock file is not deleted to infer stale ownership.
- Private lifecycle generation checks and recovery markers remain private and are coordinated through the package session API.

## Local verification

Passed:

- Package tests Release build and formatting verification: 0 warnings, 0 errors.
- Service probe Release build: 0 warnings, 0 errors.
- Private Agent solution Release build using the local package feed: 0 warnings, 0 errors.
- Public setup and Agent Release builds using the local package feed: 0 warnings, 0 errors.

Not executed locally: runtime DPAPI/ACL tests. MSTest assembly loading was blocked by Windows Application Control (`0x800711C7`).

## Hosted Windows evidence

The package source was pushed to the public repository's dedicated `agent-credentials-package-v1` branch. Only generic package code, tests, and its acceptance workflow were pushed; no public setup/Agent application changes or private lifecycle source were published.

| Run | Commit | Result | Evidence |
|---|---|---|---|
| `50543819612` | `abc41eef41f95fad5324939462da986e383877f2` | Failed, 0/15 passed | All tests failed while test fixtures supplied an existing parent directory with an ACL that the package correctly rejected. Native service stage and publication were skipped. |
| `50544157438` | `9741dc58e100b53047a8f1d55ad8ab3a4238cf98` | Failed, 14/15 passed | The remaining test retained its verification session's exclusive lock while starting a writer. Native service stage and publication were skipped. TRX artifact was uploaded. |

The test lock-lifetime correction (`263f7a6`) and archive normalization/manual-publication gate (`fba24dd`) are now pushed to the package branch, followed by workflow trigger hardening in `831ac58c808e1e31e44e1f6c4d992660690d53fe`. Package-branch pushes no longer launch the full Windows acceptance workflow; pull requests and manual dispatch remain available. Publishing requires a manual dispatch with the explicit publish input. Two normalized local builds produced the same SHA-256, `6912090324CAEB45034B9D88621871E5A084F27AE5F91BC5EFE940D6ED46A030`. This is a candidate checksum only, not a registry or accepted release checksum. The package was not published, consumer lockfiles were not updated, and the fixes have not been hosted-validated.

## Remaining work and decision

1. The corrected test suite and actual LocalService acceptance have not passed on a hosted runner. The two permitted Stage 7.3.1 Windows runs were exhausted; no third run was started.
2. The package `1.0.0` has not been published. Its final registry hash is unavailable, so consumer lockfiles cannot yet be synchronized to the exact published artifact.
3. The private adapter and public setup/Agent runtime paths have only build evidence; private Windows acceptance was not run.
4. PostgreSQL migration, integration, and HTTP acceptance passed in run `50546508513`; see `STAGE_7_3_1_DATABASE_MIGRATION_REVIEW.md`.

Do not treat the initial ACL gap as accepted and do not start Stage 7.3.2. Stop for owner review; Windows acceptance must be scheduled under a separately authorized validation stage because the Stage 7.3.1 two-run limit has been reached.
