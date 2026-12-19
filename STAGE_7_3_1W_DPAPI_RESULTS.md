# Stage 7.3.1-W — DPAPI Results

## Required behavior

The package uses Windows Data Protection API with `DataProtectionScope.LocalMachine`. The acceptance probe was designed to exercise protected writes, replacement, backup readback, ciphertext-at-rest checks, and decryption after restarting the same SCM service under LocalService.

## Evidence

| Check | Result | Evidence |
|---|---|---|
| Release test suite, including machine-DPAPI test | Passed, 18/18 | Both hosted runs' `credential-store-tests.trx`; executed as hosted runner identity, not LocalService. |
| Cross-process restart test | Passed, 3/3 repeated per run | `restart-1.trx`, `restart-2.trx`, and `restart-3.trx` in both hosted runs. These are package lock/restart tests, not the SCM service restart test. |
| LocalService DPAPI write/read | Not verified | Final native evidence reports `firstStartWriteRead: NotStarted`. |
| Protected data at rest under LocalService | Not verified | Final native evidence reports `ciphertextAtRest: NotStarted`; no ACL readback was collected. |
| Read after LocalService service restart | Not verified | Final native evidence reports `serviceRestartRead: NotStarted`. |
| Corrupted DPAPI payload fails closed | Unit test passed | `CorruptProtectedPayloadFailsClosedAndIsNotRepaired` passed in the hosted test suite; execution was not under LocalService. |
| Local test execution | Blocked | MSTest executor launch was blocked by Application Control (`0x800711C7`). |

## Hosted run details

- First new run: [50548725646](https://github.com/markeriz/direct-print-cloud-public/actions/runs/50548725646), source `1b69da034631a82138237c9ba164e3d74959df69`. Native harness cleanup failed before usable native evidence was written.
- Final authorized run: [50549001392](https://github.com/markeriz/direct-print-cloud-public/actions/runs/50549001392), source `4efb188f2ae72973b78310c0c97a3026511b89b0`. The native acceptance returned `UnauthorizedAccessException`; no successful DPAPI operation under LocalService is evidenced.

**Conclusion:** Passing package tests do not establish LocalService DPAPI acceptance. This requirement remains incomplete.

## Follow-up local attempt

After correcting harness ACL inheritance, a local SCM attempt created the service with `NT AUTHORITY\LocalService`, but Windows Application Control blocked the service probe DLL (`0x800711C7`; Code Integrity events 3077/3033). SCM reported timeout 1053. The service and test resources were removed. This is **Blocked by unavailable execution policy**, not a DPAPI pass; the worker did not run and the hosted two-run limit prevents another hosted attempt without renewed authorization.
