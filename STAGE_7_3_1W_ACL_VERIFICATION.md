# Stage 7.3.1-W — ACL Verification

## Test coverage added

The package test suite now checks protected DACLs, owner and exact service/System/Administrators rules for the credential parent, data directory, credential file, persistent lock, temporary file, and backup. It also checks that an insecure existing parent is rejected without repair and that corrupted protected data is not silently repaired.

These tests passed in both hosted runs, as did the rest of the 18-test suite. They ran under the hosted runner identity and are not a substitute for inspecting the real store created by LocalService.

## Native ACL evidence

**Not verified.** In run [50549001392](https://github.com/markeriz/direct-print-cloud-public/actions/runs/50549001392), the uploaded `credential-store-native-evidence.json` contains an empty `aclReadback` object. The service list is empty; native acceptance failed with `UnauthorizedAccessException` before the ACL assertions recorded evidence.

Consequently, there is no verified readback for:

- Dedicated package parent and data directories.
- Credential file, temporary file, backup, or persistent lock.
- Protected DACL and expected owner under LocalService.
- Denial of credential-file reads by NetworkService.
- Removal of temporary unauthorized-test ACEs.

The final cleanup artifact records `testRootRemoved=false` and `Test root cleanup failed (UnauthorizedAccessException)`. The test root was not verified as removed by that hosted run.

## Follow-up harness correction

Local reproduction found that applying directory-inheritable ACEs recursively to an already-created service result file produced a protected empty DACL (`D:PAI`). The acceptance script now applies ACLs to empty harness directories before creating files or copying the probe, so children inherit the expected LocalService/Admin/System rules. It also captures the harness ACL readback. A local post-fix run confirmed LocalService inherited Modify on the result file and Read/Execute on the probe executable, and verified cleanup.

This only validates harness provisioning. Local Application Control blocked the probe DLL before it could exercise the package ACLs. The corrected harness has not run on hosted Windows; actual package ACL readback and NetworkService denial remain unverified.

## Conclusion

The added Windows ACL tests are useful regression coverage, but the required native package ACL acceptance under the intended service identity did not pass. No claim is made that the production ACL policy is insecure or secure based on these incomplete native results.
