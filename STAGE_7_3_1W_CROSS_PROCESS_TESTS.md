# Stage 7.3.1-W — Cross-Process Test Results

## Hosted results

The corrected `ProcessCrashReleasesCrossProcessLockWithoutDeletingLockFile` test passed in the full test suite and in all three dedicated repeat runs in each authorized run:

- Run [50548725646](https://github.com/markeriz/direct-print-cloud-public/actions/runs/50548725646): 18/18 package tests passed; restart test repeated 3/3.
- Run [50549001392](https://github.com/markeriz/direct-print-cloud-public/actions/runs/50549001392): 18/18 package tests passed; restart test repeated 3/3.

Other related tests in the suite passed, including live-owner waiting, bounded lock timeout/cancellation, concurrent process writes, crash recovery, and atomic replacement preservation. Each run's TRX files are in the `windows-credential-store-results` artifact.

## Distinction from native service restart

These package tests validate cross-process lock release and reacquisition. They do **not** prove that the Windows SCM service started under LocalService, used LocalMachine DPAPI, or recovered the credential after a service restart. The native evidence for run `50549001392` shows `serviceRestartRead: NotStarted`.

Local test execution was blocked by Windows Application Control (`0x800711C7`); no workaround was attempted.

## Conclusion

Cross-process package regression coverage passed on hosted Windows. LocalService service-restart acceptance remains incomplete.
