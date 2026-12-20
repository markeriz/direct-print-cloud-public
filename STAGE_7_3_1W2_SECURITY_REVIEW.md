# Stage 7.3.1-W2 — Security Review

## Scope and evidence

Reviewed the credential-store implementation, LocalService and NetworkService probes, corrected native acceptance harness, package tests, and all repository workflow publication paths. The W2 hosted run was [50551222353](https://github.com/markeriz/direct-print-cloud-public/actions/runs/50551222353), on source `839512a9ee4d4243ce6a3c01aaf1da1f006453fd`, Windows Server 2022 image `20261213.394.1`. Its native acceptance passed; publication job `155981032188` was skipped because the dispatch used `publish=false`.

## Finding

### HIGH — Package publisher accepted unprotected manual-dispatch refs

**Affected file:** `.github/workflows/windows-credential-store.yml`  
**Original condition:** `workflow_dispatch` and `inputs.publish == true` only.

The publisher could be dispatched from an arbitrary branch. A contributor able to dispatch could select a branch containing modified package source and tests, pass the same-branch acceptance job, and publish with the job's `packages: write` token. This was a workflow supply-chain exposure, not a confirmed credential-store implementation defect.

**Mitigation applied locally:** The publisher now additionally requires `github.ref == 'refs/heads/main'` and `github.actor == 'markeriz'`. The repository reports `main` as protected with strict required status checks; the package feature branch has no branch protection. This keeps the current feature-branch acceptance invocation from publishing and reserves publication for an explicit owner dispatch from the protected default branch.

**Verification status:** The mitigation is a local, uncommitted workflow change made after the one authorized W2 run. The run confirms the original invocation used `publish=false` and the publish job was skipped, but it does not exercise the new condition. No second hosted run was triggered, as prohibited by the W2 one-run limit. The remote branch therefore still needs the owner-reviewed workflow update before this finding can be considered operationally closed.

## Other review areas

- **DPAPI:** LocalMachine scope; native write/read, protected backup readback, ciphertext-at-rest checks, and service restart passed under actual LocalService.
- **ACLs:** Actual owner/DACL readbacks passed for parent/data directories, credential/temp/backup/lock files. NetworkService read denial passed. Insecure existing parent and corrupt payload fail-closed tests passed in the package suite.
- **Locking and atomic replacement:** Windows package suite 18/18 passed; dedicated process-crash lock-release test passed 3/3 repetitions. Native LocalService performed atomic replacement and restart recovery.
- **Plaintext and secrets:** No plaintext test payload was found in the protected files. Acceptance values are dummy fixtures; no production credential was logged or stored in the artifacts.
- **Publication:** No package/release/tag was published or created. The workflow has no push-triggered package publish job; publication is a separate manual path. The current run's publish job was skipped.
- **Other workflows:** `ci.yml` uses read-only repository permissions and has no package feed publish job.

## Disposition

No confirmed Critical or High credential-store implementation defect was found. The publication-gate finding is mitigated in the local worktree but remains open on the remote branch pending owner review and validation. The package source passed the hosted native acceptance; do not treat the whole stage as complete until that workflow security gate is settled.
