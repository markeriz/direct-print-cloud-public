# Stage 7.3.1-W2 — DPAPI Results

## Run context

- Tested source: `839512a9ee4d4243ce6a3c01aaf1da1f006453fd`
- Hosted run: [50551222353](https://github.com/markeriz/direct-print-cloud-public/actions/runs/50551222353)
- Runner: Windows Server 2022, image `20261213.394.1`
- Native identity: `NT AUTHORITY\LocalService`, SID `S-1-5-19`
- Package: `DirectPrintCloud.WindowsCredentialStore` `1.0.0`
- Native evidence: artifact `windows-credential-store-results`, file `credential-store-native-evidence.json`

The run completed successfully. The worker asserts its effective Windows SID before touching the store. Its actual SID marker and result are checked by the orchestrator; the run would fail if either differed from `S-1-5-19`. The SCM evidence independently shows the service configured as `NT AUTHORITY\LocalService`.

## Results

| Check | Result | Evidence |
|---|---|---|
| LocalMachine DPAPI write/read | Passed | Native worker created and read the credential while running as LocalService. |
| Protected backup readback | Passed | LocalService decrypted and compared the retained prior credential after atomic replacement. |
| Separate-process/service restart persistence | Passed | Same SCM service was stopped and restarted; a new service process read the prior credential successfully. |
| Ciphertext at rest | Passed | Native probe searched protected temporary and credential files for the dummy test payload; no plaintext match. |
| NetworkService plaintext exposure | Passed | Actual NetworkService SID `S-1-5-20` was denied credential-file read access. |
| Corrupt protected payload fails closed | Passed in package tests | `CorruptProtectedPayloadFailsClosedAndIsNotRepaired` passed in the Windows package suite. This unit test ran as hosted runner identity `runneradmin`, not LocalService. |
| LocalService behavior after corrupted payload | Not separately exercised | The native LocalService flow covers write, replacement, recovery, and restart, but does not inject corrupted ciphertext into the service store. |

The main package test TRX records 18/18 passed. No credential plaintext or production credential was included in evidence. The test values are non-secret acceptance fixtures.

## Limitations

The native evidence JSON persists the expected SID and SCM `StartName`; it does not retain the transient readiness marker as a separate observed-SID field. The executed worker and orchestrator explicitly compare the actual SID to `S-1-5-19`, and the native step passed. Event Log was not used by the probe.

## Conclusion

LocalMachine DPAPI persistence and restart behavior passed under the actual LocalService service process. Corruption handling passed the Windows package test suite, but a corrupted payload was not injected into the LocalService acceptance service itself.
