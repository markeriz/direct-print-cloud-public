# Stage 7.3.1-W2 — Windows Acceptance

## Status

**BLOCKED — ACCEPTANCE WORKFLOW SECURITY NOT VERIFIED**

The corrected credential-store source passed the authorized hosted Windows acceptance run. A separate high-severity publication-gate issue was identified afterward and mitigated in the local worktree. The one authorized W2 run has already been used, so that workflow change has not been exercised by another hosted run or pushed to the remote branch.

## Source and hosted run

- Repository: `markeriz/direct-print-cloud-public`
- Branch: `agent-credentials-package-v1`
- Tested source commit: `839512a9ee4d4243ce6a3c01aaf1da1f006453fd`
- ACL-harness correction included: `8781dcbe5f6223e45483460451c9c8d5703b464b`
- Run: [50551222353](https://github.com/markeriz/direct-print-cloud-public/actions/runs/50551222353)
- Event: `workflow_dispatch`, explicitly invoked with `publish=false`
- Runner: Windows Server 2022 (`windows-2022`), image `win22` / `20261213.394.1`
- Acceptance job `155980558009`: passed
- Package-publish job `155981032188`: skipped
- Artifact: `windows-credential-store-results`

The native evidence records `sourceCommit=839512a9ee4d4243ce6a3c01aaf1da1f006453fd`, package version `1.0.0`, `status=Passed`, and the actual hosted runner identity. The acceptance worker obtains `WindowsIdentity.GetCurrent().User.Value`, writes it to a readiness marker, and the orchestrator fails unless it equals LocalService SID `S-1-5-19`; its result is independently checked for that SID. SCM snapshots also identify `NT AUTHORITY\LocalService`. The final JSON records the expected SID and SCM identity, but not a separate persisted `observedServiceSid` field.

## Results

| Requirement | Result | Evidence |
|---|---|---|
| Locked restore and Release builds | Passed | Restore/build steps for package, tests, and service probe all succeeded. |
| Package tests | Passed | TRX: 18/18 passed, 0 failed. |
| Cross-process restart/lock test | Passed | Dedicated process-crash lock-release test passed 3/3 additional repetitions. |
| Formatting | Passed | Package tests and service probe `dotnet format --verify-no-changes` passed. |
| Reproducible package | Passed | Two normalized archives identical; SHA-256 `58FFFD66078E5A6067EC3E0E0DFBF0CB71DCECC3AB36CE2DCC8407A6DD927C75`. |
| LocalService DPAPI, ACL, restart | Passed | Native service probe and ACL readback passed; details in the DPAPI and ACL reports. |
| NetworkService denial | Passed | Actual `S-1-5-20` process was denied credential-file read access. |
| Cleanup | Passed | Services and temporary ACL rules removed; test root/probe directory removed; no residual resources or errors. |
| Event Log | Not used | The probe creates no Event Log source; no Event Log evidence was required or produced. |
| Publication | Not performed | `publish=false`; publish job skipped. No package, release, or tag was published or created. |

## Evidence references

The uploaded artifact contains:

- `credential-store-tests.trx`
- `credential-store-repeat-tests/restart-1.trx` through `restart-3.trx`
- `credential-store-native-evidence.json`
- `credential-store-cleanup.txt`
- `credential-store-package-reproducibility.txt`

The W1 reports remain historical snapshots of the earlier failed native attempts; this W2 report supersedes their readiness conclusion.

## Not executed and remaining gate

- No W2 local service-identity execution was performed; the hosted Windows run supplied the native execution.
- No second hosted run was triggered or is authorized in this effort.
- The publisher restriction added after run 50551222353 is a local, uncommitted workflow change and therefore is not covered by that run. It must be reviewed and validated before the package branch is treated as ready for later publication.
- The pre-existing untracked `packages/WindowsCredentialStore.Tests/TestResults/` directory was preserved and not included in changes.

Do not start Stage 7.3.2 until the publication-gate change is reviewed and the owner explicitly decides whether to authorize further hosted validation.
