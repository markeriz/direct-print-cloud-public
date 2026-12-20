# Stage 7.3.1-W2 — ACL Verification

## Run context

- Tested source: `839512a9ee4d4243ce6a3c01aaf1da1f006453fd`
- Hosted run: [50551222353](https://github.com/markeriz/direct-print-cloud-public/actions/runs/50551222353)
- Runner: Windows Server 2022, image `20261213.394.1`
- Store owner/service identity: LocalService, SID `S-1-5-19`
- Artifact: `windows-credential-store-results/credential-store-native-evidence.json`

## Readback results

Native evidence captured owner SID, protected-DACL state, SDDL, and enumerated ACEs after the package created the store. The following objects were read back with owner `S-1-5-19`, protected DACLs, and only the expected LocalSystem (`S-1-5-18`), LocalService (`S-1-5-19`), and Builtin Administrators (`S-1-5-32-544`) store rules:

- Dedicated store parent and credential data directory.
- Credential file, protected temporary file, backup file, and persistent lock file.
- Credential and lock files after replacement and restart.
- Credential directory/file after the unauthorized-access test.

Actual package ACL assertions passed. The native harness separately records its evidence-directory and probe-directory ACLs; the probe directory grants NetworkService read/execute only so the denial service can start. The store itself does not grant NetworkService access. Actual NetworkService (`S-1-5-20`) credential-file read was denied, and the final store ACL was read back after the temporary test ACE was removed.

## Harness inheritance correction

The tested source includes commit `8781dcbe5f6223e45483460451c9c8d5703b464b`. It applies ACLs to empty harness directories before creating result files or copying probe files, avoiding the earlier recursive-ACL ordering defect. Hosted evidence shows the harness files inherited the intended rules; the package ACL readbacks were distinct from the harness setup.

## Fail-closed and cleanup

- `ExistingInsecureParentFailsClosedWithoutRepairingItsAcl`: passed in the 18-test package suite.
- Native cleanup: both services removed, temporary ACL rules removed, test root and probe directory removed, `residualResources=[]`, and `errors=[]`.
- No existing insecure production directory was repaired by the acceptance harness.

## Not verified

No separate effective-access probe was run as LocalSystem or Builtin Administrators. Their explicit ACEs and the full package ACL assertions were read back, but the native probe specifically tested denial under NetworkService. ACL evidence is from the isolated hosted test root, not a production installation path.
