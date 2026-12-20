# Stage 7.3.1-W — Security Review

## Scope reviewed

Reviewed the credential-store tests, LocalService and NetworkService probes, native acceptance orchestration, package build/test workflow, and publication conditions. The production credential-store implementation was not changed in this stage.

## Findings

1. **High — Native security guarantees remain unverified.** The final hosted acceptance did not record LocalService DPAPI, package ACL readback, or unauthorized-access denial. Local Application Control blocked the probe DLL, and the two authorized hosted runs are exhausted.
2. **Medium — Acceptance harness ACL inheritance defect, corrected but not hosted-validated.** Local reproduction showed that recursively applying directory-inheritable ACEs to existing files could leave the result file with an empty protected DACL. The harness now applies ACLs before creating/copying children and records diagnostic evidence. The final correction is commit `8781dcbe5f6223e45483460451c9c8d5703b464b`.
3. **No confirmed credential disclosure or exploitable production-store defect was established.** This is not a pass: production security requirements are not verified under the intended identity.

## Publication safeguards

- The workflow has no push-triggered package publication.
- Publication is gated on `workflow_dispatch` with `inputs.publish == true`.
- Both authorized manual runs explicitly set `publish=false`; the `Publish generic package` job was skipped in both.
- No package, release, or tag was published or created.

## Test evidence and limitations

- Both hosted runs: locked restores, Release builds, formatting checks, package tests, repeated cross-process tests, and normalized package reproducibility checks passed.
- Final native run: Windows Server 2022 image `20261213.394.1`; native step failed; no LocalService/NetworkService acceptance passed.
- Post-fix local harness: result-file and probe-executable inheritance and cleanup passed; actual worker execution was blocked by Application Control (`0x800711C7`, Code Integrity 3077/3033).

## Disposition

Do not treat this stage as accepted. The owner should authorize a fresh hosted run for commit `8781dcbe5f6223e45483460451c9c8d5703b464b` before advancing; the two-run limit for the original effort has been consumed.
