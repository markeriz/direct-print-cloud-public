# DirectPrintCloud.WindowsCredentialStore

Version `1.0.0` is a generic Windows-only credential-file persistence library. It contains no Agent lifecycle, enrollment, rotation, revocation, recovery policy, backend integration, or DirectPrintCloud-specific credential schema.

## Public API

1. Construct `WindowsCredentialFileStoreOptions` with a dedicated data directory, one primary filename, the service account SID, an optional maximum payload size (default 1 MiB), and optional bounded lock timeout (default 10 seconds).
2. Construct `WindowsCredentialFileStore` from the options.
3. Call `OpenSessionAsync` and dispose the returned `WindowsCredentialFileSession` to release the cross-process lock.
4. Use `RecoverAtomicWriteAsync` before first access or after an interrupted simple replacement. A clean empty store is accepted; an indeterminate empty store is not. Use `CreateAsync` for first persistence, `ReplaceAsync` for atomic replacement, `ReadAsync` for retrieval, and `DeleteAsync`/`MoveAsync` for removal or quarantine.
5. For a higher-level multi-file lifecycle managed by the caller, use `MarkIndeterminate` during the transition and `CompleteCoordinatedTransactionAsync` only after deleting the caller's transaction markers. The package verifies the declared primary-file outcome and refuses to clear the journal while any other managed file remains.
6. Clear returned byte arrays with `CryptographicOperations.ZeroMemory` after consuming credential data.

```csharp
var options = new WindowsCredentialFileStoreOptions(
    directoryPath,
    "credential.bin",
    new SecurityIdentifier(WellKnownSidType.LocalServiceSid, null).Value);
var store = new WindowsCredentialFileStore(options);
await using var session = await store.OpenSessionAsync(cancellationToken);
await session.RecoverAtomicWriteAsync("credential.bin", cancellationToken);
var bytes = await session.ReadAsync("credential.bin", cancellationToken);
```

## Security boundary and guarantees

- The caller supplies the path and service SID. The library stores no paths, credentials, or environment-specific configuration by default.
- Payload bytes are protected with Windows DPAPI `LocalMachine` scope. No plaintext is written to disk or logged.
- The dedicated parent/data directories and every managed file use protected, explicit ACLs for the configured service SID, LocalSystem, and Builtin Administrators. Directory and file ACLs are verified before access; reparse points and unexpected access rules fail closed.
- A persistent lock file plus an exclusive Windows file handle serializes readers and writers across processes. The handle is released by Windows when the owning process exits; the persistent file is not deleted to infer stale ownership.
- Writes use a DPAPI-protected temporary file, durable flush, read-back verification, and same-directory atomic move/replace. Replacements retain a protected backup until the new payload is verified.
- `RecoverAtomicWriteAsync` accepts a clean empty store, a valid committed target, a unique valid backup, or a unique valid initial temporary file. An indeterminate empty store, ambiguous/corrupt states, and active transaction markers are rejected for explicit recovery. The API does not expose a direct operation to clear the indeterminate journal flag.
- Lock waits are bounded and cancellation-aware. Protection, ACL, corruption, contention, and recovery failures are surfaced as typed exceptions.
- Service identity and LocalSystem ACL rules are merged when the configured service SID is LocalSystem, avoiding duplicate ACEs while retaining least privilege.

## Limitations

- Windows 10 version 1809 / Server 2019 or later and .NET 10 are required.
- DPAPI machine scope is not a substitute for file ACLs. Anyone able to read a machine-protected payload may be able to decrypt it on that computer.
- The configured data directory is dedicated to this store; unexpected files cause fail-closed ACL or recovery errors.
- Callers remain responsible for validating the meaning/schema of returned bytes, coordinating application-level transitions, and clearing plaintext buffers.
- Public packages on GitHub Packages require registry authentication for restore. Consumers need a least-privilege package-read credential; do not commit it to source.

## Package provenance and upgrades

- Source repository: `https://github.com/markeriz/direct-print-cloud-public`
- Source path: `packages/WindowsCredentialStore`
- Package ID/version: `DirectPrintCloud.WindowsCredentialStore` `1.0.0`
- Hosted Windows acceptance builds and runs a separate temporary Windows Service under the actual `NT AUTHORITY\LocalService` identity, then verifies its LocalMachine DPAPI round-trip and exact file ACL. The service and test resources are removed and checked by the acceptance script.
- Package publication is a separate manual workflow dispatch after Windows acceptance; an authorized owner must explicitly approve publication.
- Exact source commit and SHA-256 package checksum are recorded in the Stage 7.3.1 package validation report after publication.
- Consumers must pin an exact package version. Upgrade by changing the explicit version only after reviewing release notes, validating the new package checksum/provenance, and running the Windows acceptance suite.
