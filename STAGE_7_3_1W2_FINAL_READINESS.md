# Stage 7.3.1-W2 — Final Readiness

## Final status

**BLOCKED — ACCEPTANCE WORKFLOW SECURITY NOT VERIFIED**

The credential-store implementation and corrected LocalService harness passed the one authorized hosted W2 acceptance run. A high-severity publication workflow issue was discovered during independent review. A fail-closed guard has been added locally, but the only permitted W2 hosted run was already consumed before that change. The remote branch has not received or exercised the mitigation.

## Acceptance matrix

| Criterion | Result | Evidence / limitation |
|---|---|---|
| Exact branch/source reviewed | Passed | `agent-credentials-package-v1`, tested SHA `839512a9ee4d4243ce6a3c01aaf1da1f006453fd`; correction `8781dcbe...` is an ancestor. |
| Locked restore and Release build | Passed | All hosted restore/build steps succeeded. |
| Package tests | Passed | 18/18, 0 failures. |
| Cross-process locking/restart | Passed | Three repeated process-crash lock-release tests passed; the tests ran as runneradmin. |
| LocalService identity and DPAPI | Passed | Actual SID comparison and SCM identity checks passed; LocalMachine write/read, protected backup, and restart readback passed. |
| ACL readback and unauthorized denial | Passed | Protected store objects read back as owned by LocalService with expected principals; NetworkService read denied. |
| Atomic replacement/recovery | Passed with scope note | Native LocalService replacement and restart recovery passed; process-crash/recovery cases passed in the Windows package suite as runneradmin. |
| Cleanup and service lifecycle | Passed | Services, temporary ACLs, test root, and probe directory removed; no residual resources/errors. |
| Reproducibility and formatting | Passed | Normalized package hashes identical; both format checks passed. |
| Publication remains disabled in this run | Passed | `publish=false`; publish job skipped; no package/release/tag created. |
| Publisher security after mitigation | Not verified | Local workflow change requires protected `main` and actor `markeriz`; it was not in run 50551222353 and is not on the remote branch. |

## Run record

- Run: [50551222353](https://github.com/markeriz/direct-print-cloud-public/actions/runs/50551222353)
- Source SHA: `839512a9ee4d4243ce6a3c01aaf1da1f006453fd`
- Runner: Windows Server 2022 (`win22`, image `20261213.394.1`)
- Acceptance job: `155980558009` — success
- Publish job: `155981032188` — skipped
- Main test suite: 18/18 passed
- Repeated restart tests: 3/3 passed
- Reproducibility SHA-256: `58FFFD66078E5A6067EC3E0E0DFBF0CB71DCECC3AB36CE2DCC8407A6DD927C75`
- Artifact: `windows-credential-store-results` (native evidence, cleanup, package reproducibility, and TRX files)

## Repository and change status

The remote branch was at `839512a9ee4d4243ce6a3c01aaf1da1f006453fd` when tested. The worktree contains the six W2 reports and a local workflow publisher-gate edit. The pre-existing untracked test-results directory was preserved and not staged. No package, release, or tag was published; no branch was merged and no public application source was changed.

## Required next action

Owner review is required for the local workflow guard and these reports. Do not bypass CI or exceed the one-run limit. If the owner wants the mitigation pushed and hosted-validated, obtain explicit authorization for the additional run before doing so. Do not start Stage 7.3.2 until the workflow security finding is closed.
