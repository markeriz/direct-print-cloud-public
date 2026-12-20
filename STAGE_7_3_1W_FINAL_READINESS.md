# Stage 7.3.1-W — Final Readiness

## Decision

**CHANGES REQUIRED — WINDOWS SECURITY DEFECTS REMAIN**

## Acceptance matrix

| Requirement | Status | Evidence |
|---|---|---|
| Locked restore | Passed | Library, tests, and service probe restored in both hosted runs and locally. |
| Release build | Passed | Hosted package/test builds and local test/probe builds passed; local builds reported zero warnings and errors. |
| Package unit tests | Passed | 18/18 in both hosted runs. |
| Repeated cross-process restart test | Passed | 3/3 per hosted run, plus passing occurrence in each full suite. |
| Formatting | Passed | Test and service-probe formatting verification passed in both hosted runs and locally. |
| Package reproducibility | Passed per source/toolchain run | Run `50548725646`: matching SHA-256 `133F11E1EC0EE07A71C548F05D020D3BC52A2BE8A393D4B22A80F9CAE54512B3`; run `50549001392`: matching SHA-256 `1EEF6AD4389860B45CE8966FB2CFBA35EDE404513427E3B761CEAD0D734530E0`. |
| LocalService identity and DPAPI | Not verified | Final native evidence reports all relevant stages `NotStarted`. |
| Actual ACL readback | Not verified | Final evidence has empty `aclReadback`. |
| NetworkService denial | Not verified | `accessAttempt: NotStarted`. |
| Native service restart and recovery | Not verified | `serviceRestartRead: NotStarted`. |
| Native cleanup | Failed | `testRootRemoved=false`; cleanup error is `UnauthorizedAccessException`. |
| Publication disabled | Passed | Both manual dispatches used `publish=false`; publish jobs skipped. |

## Post-review remediation (not hosted-validated)

Local reproduction identified a harness ACL-ordering defect: recursive ACL reset after creating the result file yielded a protected empty DACL. Commit `8781dcbe5f6223e45483460451c9c8d5703b464b` applies ACLs before creating/copying child files, captures diagnostic and harness ACL evidence, removes the empty SCM password parameter, and grants cleanup access only after services stop. A local probe confirmed inherited harness-file permissions and successful resource cleanup.

The local service worker still could not run: Application Control blocked the DLL (`0x800711C7`, Code Integrity 3077/3033), producing SCM timeout 1053. No credential-store operation under LocalService was executed. This follow-up commit was pushed after the two authorized hosted runs and has not been hosted-validated.

## Commands and test outcomes

Local:

- `dotnet restore ... --locked-mode` for library, tests, and service probe — passed.
- `dotnet build ... --configuration Release --no-restore` for tests and service probe — passed, zero warnings/errors.
- `dotnet format ... --verify-no-changes --no-restore` for tests and service probe — passed.
- PowerShell parser validation for acceptance and normalization scripts — passed.
- Local normalized package builds — identical SHA-256 `A7539F70E769D2C68D0EAD8BC3C06F1C9F08B78ABCF769884D3B5E0A56EDE77A`.
- Focused local MSTest launch — blocked by Application Control (`0x800711C7`); original TRX preserved.

Hosted:

- Run `50548725646`, source `1b69da034631a82138237c9ba164e3d74959df69`: 18/18 tests and 3/3 repeated restart tests passed; native script failed on unsupported `Select-Object -Reverse`.
- Run `50549001392`, source `4efb188f2ae72973b78310c0c97a3026511b89b0`: 18/18 tests and 3/3 repeated restart tests passed; native acceptance failed with `UnauthorizedAccessException` and cleanup did not remove the test root.
- Runner: Windows Server 2022, image version `20261213.394.1`.
- The authorized maximum of two new hosted runs has been used.
- The final harness correction commit `8781dcbe5f6223e45483460451c9c8d5703b464b` is not covered by either hosted run.

## Git and publication

- Acceptance code is on `agent-credentials-package-v1`; latest code SHA is `8781dcbe5f6223e45483460451c9c8d5703b464b`.
- Latest hosted-tested code SHA is `4efb188f2ae72973b78310c0c97a3026511b89b0`; the harness correction is not covered by a hosted run.
- No package or release was published; no tag was created.
- Public application branches were not modified.
- The local Application Control-blocked TRX remains untracked and preserved; it is not included in the report commit.

## Remaining work and next step

The reproduced harness ACL-ordering defect has been corrected locally, but hosted verification remains outstanding. The owner must authorize a new hosted run for the latest commit. Until that run proves LocalService DPAPI, package ACL readback, NetworkService denial, restart/recovery, and cleanup, this stage does not meet acceptance criteria. Do not start Stage 7.3.2.
