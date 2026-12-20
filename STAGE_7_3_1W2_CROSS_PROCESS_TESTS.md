# Stage 7.3.1-W2 — Cross-Process Tests

## Run context

- Tested source: `839512a9ee4d4243ce6a3c01aaf1da1f006453fd`
- Hosted run: [50551222353](https://github.com/markeriz/direct-print-cloud-public/actions/runs/50551222353)
- Runner: Windows Server 2022, image `20261213.394.1`
- Artifact: `windows-credential-store-results`, including the package TRX and three repeated TRX files

## Results

The complete Windows package suite passed **18/18**. Relevant cases include:

- `ProcessCrashReleasesCrossProcessLockWithoutDeletingLockFile`
- `SecondProcessWaitsForLiveLockOwnerThenCompletes`
- `ConcurrentProcessesSerializeLifecycleWrites`
- `ConcurrentReadersAndWritersSeeOnlyWholePayloads`
- `LockWaitTimesOutAndCanBeCancelledWithoutReleasingLiveOwner`
- `ProcessCrashDuringReplaceRecoversCommittedPayloadAfterRestart`
- `FailedReplacementCanRecoverTheLastCommittedPayload`

The dedicated cross-process crash/lock-release test was repeated independently three times; `restart-1.trx`, `restart-2.trx`, and `restart-3.trx` each report 1/1 passed. The test verifies lock release after the owning process exits without deleting the persistent lock file. The bounded timeout and concurrent-writer cases also passed.

## LocalService scope

The separate hosted native probe ran the actual credential store under LocalService, acquired and retained the persistent lock through writes, restarted the same SCM service, recovered/read the stored credential, and verified the lock file remained protected. The competing-process lock tests above ran in the hosted test process as `runneradmin`, not as LocalService. The probe did not launch a second LocalService process to contend on the lock.

## Cleanup and evidence

The cleanup artifact records service removal, temporary ACL restoration, test-root/probe-directory removal, no residual resources, and no cleanup errors. No test fixture was reported as retaining a session or lock during the competing-writer tests.

## Not executed

No additional cross-process test run was started after the W2 hosted run. The one authorized new W2 run is complete; no second run was triggered.
