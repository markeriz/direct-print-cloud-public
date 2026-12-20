using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using DirectPrintCloud.WindowsCredentialStore;

namespace WindowsCredentialStore.Tests;

[TestClass]
public sealed class WindowsCredentialFileStoreTests
{
    private static readonly SecurityIdentifier LocalServiceSid = new(WellKnownSidType.LocalServiceSid, null);
    private static readonly SecurityIdentifier SystemSid = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier AdministratorsSid = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly FileSystemRights ParentDirectoryRights =
        FileSystemRights.ReadAndExecute | FileSystemRights.CreateDirectories | FileSystemRights.Synchronize;
    private static readonly FileSystemRights CredentialDirectoryRights =
        FileSystemRights.ReadAndExecute
        | FileSystemRights.CreateFiles
        | FileSystemRights.DeleteSubdirectoriesAndFiles
        | FileSystemRights.Synchronize;
    private static readonly FileSystemRights CredentialFileRights =
        FileSystemRights.ReadData
        | FileSystemRights.WriteData
        | FileSystemRights.AppendData
        | FileSystemRights.ReadAttributes
        | FileSystemRights.WriteAttributes
        | FileSystemRights.ReadExtendedAttributes
        | FileSystemRights.WriteExtendedAttributes
        | FileSystemRights.ReadPermissions
        | FileSystemRights.Delete
        | FileSystemRights.Synchronize;

    [TestMethod]
    public async Task StoreUsesMachineDpapiAndExactLeastPrivilegeAcl()
    {
        var root = CreateRoot();
        try
        {
            var store = CreateStore(root);
            var secret = Encoding.UTF8.GetBytes("credential-payload-test");
            await using (var session = await store.OpenSessionAsync())
            {
                await session.CreateAsync("credential.bin", secret);
                var restored = await session.ReadAsync("credential.bin");
                Assert.IsNotNull(restored);
                CollectionAssert.AreEqual(secret, restored);
                CryptographicOperations.ZeroMemory(restored);
                session.VerifyFileSecurity("credential.bin");
                session.VerifyFileSecurity("credential.lock");
            }

            var encrypted = await File.ReadAllBytesAsync(Path.Combine(root, "Store", "Agent", "credential.bin"));
            Assert.IsFalse(Encoding.UTF8.GetString(encrypted).Contains("credential-payload-test", StringComparison.Ordinal));
            AssertAcl(Path.Combine(root, "Store"), isDirectory: true, ParentDirectoryRights);
            AssertAcl(Path.Combine(root, "Store", "Agent"), isDirectory: true, CredentialDirectoryRights);
            AssertAcl(Path.Combine(root, "Store", "Agent", "credential.bin"), isDirectory: false, CredentialFileRights);
            AssertAcl(Path.Combine(root, "Store", "Agent", "credential.lock"), isDirectory: false, CredentialFileRights);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task EmptyStoreCanRecoverBeforeFirstCredentialIsWritten()
    {
        var root = CreateRoot();
        try
        {
            await using var session = await CreateStore(root).OpenSessionAsync();
            await session.RecoverAtomicWriteAsync("credential.bin");
            Assert.IsNull(await session.ReadAsync("credential.bin"));

            var value = Encoding.UTF8.GetBytes("initial-credential");
            await session.CreateAsync("credential.bin", value);
            var restored = await session.ReadAsync("credential.bin");
            Assert.IsNotNull(restored);
            CollectionAssert.AreEqual(value, restored);
            CryptographicOperations.ZeroMemory(restored);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task EmptyPayloadIsRejectedBeforePersistence()
    {
        var root = CreateRoot();
        try
        {
            await using var session = await CreateStore(root).OpenSessionAsync();
            try
            {
                await session.CreateAsync("credential.bin", ReadOnlyMemory<byte>.Empty);
                Assert.Fail("An empty credential payload must be rejected.");
            }
            catch (ArgumentOutOfRangeException)
            {
            }

            Assert.IsFalse(File.Exists(Path.Combine(root, "Store", "Agent", "credential.bin")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task EmptyStoreWithIndeterminateJournalFailsClosed()
    {
        var root = CreateRoot();
        try
        {
            await using var session = await CreateStore(root).OpenSessionAsync();
            session.MarkIndeterminate();
            try
            {
                await session.RecoverAtomicWriteAsync("credential.bin");
                Assert.Fail("Recovery must not clear an indeterminate journal without payload evidence.");
            }
            catch (WindowsCredentialStoreRecoveryRequiredException)
            {
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task CoordinatedTransactionCompletionRequiresItsDeclaredDurableOutcome()
    {
        var root = CreateRoot();
        try
        {
            await using var session = await CreateStore(root).OpenSessionAsync();
            await session.CreateAsync("credential.bin", Encoding.UTF8.GetBytes("committed"));
            session.MarkIndeterminate();
            await session.CompleteCoordinatedTransactionAsync(
                "credential.bin",
                WindowsCredentialStoreTransactionOutcome.ProtectedPayloadPresent);
            Assert.IsFalse(session.IsIndeterminate());

            await session.DeleteAsync("credential.bin");
            session.MarkIndeterminate();
            await session.CompleteCoordinatedTransactionAsync(
                "credential.bin",
                WindowsCredentialStoreTransactionOutcome.PayloadAbsent);
            Assert.IsFalse(session.IsIndeterminate());

            await session.CreateAsync(
                "credential.0123456789abcdef0123456789abcdef.pending",
                Encoding.UTF8.GetBytes("transaction-pending"));
            session.MarkIndeterminate();
            try
            {
                await session.CompleteCoordinatedTransactionAsync(
                    "credential.bin",
                    WindowsCredentialStoreTransactionOutcome.PayloadAbsent);
                Assert.Fail("A pending transaction artifact must prevent journal completion.");
            }
            catch (WindowsCredentialStoreRecoveryRequiredException)
            {
            }

            Assert.IsTrue(session.IsIndeterminate());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task LocalSystemServiceIdentityMergesAclRulesWithoutDuplicates()
    {
        var root = CreateRoot();
        try
        {
            await using var session = await CreateStore(root, serviceSid: SystemSid.Value).OpenSessionAsync();
            await session.CreateAsync("credential.bin", Encoding.UTF8.GetBytes("system-identity"));
            session.VerifyFileSecurity("credential.bin");

            var security = new FileInfo(Path.Combine(root, "Store", "Agent", "credential.bin"))
                .GetAccessControl(AccessControlSections.Access);
            var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier))
                .Cast<FileSystemAccessRule>()
                .ToArray();
            Assert.AreEqual(2, rules.Length);
            Assert.AreEqual(1, rules.Count(rule => rule.IdentityReference.Equals(SystemSid)
                && rule.AccessControlType == AccessControlType.Allow
                && rule.FileSystemRights == FileSystemRights.FullControl));
            Assert.AreEqual(1, rules.Count(rule => rule.IdentityReference.Equals(AdministratorsSid)
                && rule.AccessControlType == AccessControlType.Allow
                && rule.FileSystemRights == FileSystemRights.FullControl));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task ConfiguredCurrentIdentityRemainsTheCredentialStoreOwner()
    {
        var root = CreateRoot();
        try
        {
            var currentSid = WindowsIdentity.GetCurrent().User
                ?? throw new InvalidOperationException("The test process has no Windows user SID.");
            await using var session = await CreateStore(root, serviceSid: currentSid.Value).OpenSessionAsync();
            await session.CreateAsync("credential.bin", Encoding.UTF8.GetBytes("owner-check"));

            var directorySecurity = new DirectoryInfo(Path.Combine(root, "Store", "Agent"))
                .GetAccessControl(AccessControlSections.Owner);
            Assert.AreEqual(currentSid, directorySecurity.GetOwner(typeof(SecurityIdentifier)));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task AtomicReplaceKeepsPreviousVersionProtectedUntilVerified()
    {
        var root = CreateRoot();
        try
        {
            var store = CreateStore(root);
            var oldValue = Encoding.UTF8.GetBytes("old-credential");
            var newValue = Encoding.UTF8.GetBytes("new-credential");
            await using var session = await store.OpenSessionAsync();
            await session.CreateAsync("credential.bin", oldValue);
            var backupName = await session.ReplaceAsync("credential.bin", newValue, preserveBackup: true);

            Assert.IsNotNull(backupName);
            session.VerifyFileSecurity(backupName);
            var backup = await session.ReadAsync(backupName);
            var current = await session.ReadAsync("credential.bin");
            Assert.IsNotNull(backup);
            Assert.IsNotNull(current);
            CollectionAssert.AreEqual(oldValue, backup);
            CollectionAssert.AreEqual(newValue, current);
            CryptographicOperations.ZeroMemory(backup);
            CryptographicOperations.ZeroMemory(current);
            await session.DeleteAsync(backupName);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task FailedReplacementCanRecoverTheLastCommittedPayload()
    {
        var root = CreateRoot();
        try
        {
            var store = CreateStore(root);
            var oldValue = Encoding.UTF8.GetBytes("previous-value");
            await using (var session = await store.OpenSessionAsync())
            {
                await session.CreateAsync("credential.bin", oldValue);
            }

            var faultingStore = CreateStore(root, point =>
            {
                if (point == WindowsCredentialStoreFaultPoint.BeforeReplace)
                {
                    throw new IOException("Injected storage interruption.");
                }
            });
            await using (var failingSession = await faultingStore.OpenSessionAsync())
            {
                try
                {
                    await failingSession.ReplaceAsync("credential.bin", Encoding.UTF8.GetBytes("uncommitted"), false);
                    Assert.Fail("The injected replacement interruption should fail closed.");
                }
                catch (WindowsCredentialStoreUnavailableException)
                {
                }
            }

            await using var recoverySession = await store.OpenSessionAsync();
            Assert.IsTrue(recoverySession.IsIndeterminate());
            await recoverySession.RecoverAtomicWriteAsync("credential.bin");
            var restored = await recoverySession.ReadAsync("credential.bin");
            Assert.IsNotNull(restored);
            CollectionAssert.AreEqual(oldValue, restored);
            CryptographicOperations.ZeroMemory(restored);
            Assert.IsFalse(recoverySession.IsIndeterminate());
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task ExistingInsecureParentFailsClosedWithoutRepairingItsAcl()
    {
        var root = CreateRoot();
        try
        {
            var parentPath = Path.Combine(root, "Store");
            Directory.CreateDirectory(parentPath);
            var security = new DirectoryInfo(parentPath).GetAccessControl(
                AccessControlSections.Owner | AccessControlSections.Access);
            var usersSid = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);
            security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            security.AddAccessRule(new FileSystemAccessRule(
                usersSid,
                FileSystemRights.Modify,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Allow));
            new DirectoryInfo(parentPath).SetAccessControl(security);
            var originalSddl = new DirectoryInfo(parentPath)
                .GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access)
                .GetSecurityDescriptorSddlForm(AccessControlSections.Owner | AccessControlSections.Access);

            try
            {
                await using var unexpectedSession = await CreateStore(root).OpenSessionAsync();
                Assert.Fail("An existing insecure parent directory must be rejected.");
            }
            catch (WindowsCredentialStoreAclException)
            {
            }

            var finalSddl = new DirectoryInfo(parentPath)
                .GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access)
                .GetSecurityDescriptorSddlForm(AccessControlSections.Owner | AccessControlSections.Access);
            Assert.AreEqual(originalSddl, finalSddl);
            Assert.IsFalse(Directory.Exists(Path.Combine(parentPath, "Agent")));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task TemporaryBackupAndLockFilesUseExactProtectedAcl()
    {
        var root = CreateRoot();
        string? temporaryName = null;
        try
        {
            var dataDirectory = Path.Combine(root, "Store", "Agent");
            var store = CreateStore(root, point =>
            {
                if (point == WindowsCredentialStoreFaultPoint.BeforeReplace)
                {
                    var temporaryPath = Directory.EnumerateFiles(dataDirectory, "credential.*.tmp").Single();
                    temporaryName = Path.GetFileName(temporaryPath);
                    AssertAcl(temporaryPath, isDirectory: false, CredentialFileRights);
                }
            });
            await using var session = await store.OpenSessionAsync();
            await session.CreateAsync("credential.bin", Encoding.UTF8.GetBytes("previous"));
            session.VerifyFileSecurity("credential.lock");
            var backupName = await session.ReplaceAsync(
                "credential.bin",
                Encoding.UTF8.GetBytes("replacement"),
                preserveBackup: true);

            Assert.IsNotNull(temporaryName);
            Assert.IsNotNull(backupName);
            Assert.IsFalse(File.Exists(Path.Combine(dataDirectory, temporaryName)));
            session.VerifyFileSecurity("credential.bin");
            session.VerifyFileSecurity("credential.lock");
            session.VerifyFileSecurity(backupName);
            AssertAcl(Path.Combine(dataDirectory, backupName), isDirectory: false, CredentialFileRights);
            AssertAcl(Path.Combine(dataDirectory, "credential.bin"), isDirectory: false, CredentialFileRights);
            AssertAcl(Path.Combine(dataDirectory, "credential.lock"), isDirectory: false, CredentialFileRights);

            await session.DeleteAsync(backupName);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task CorruptProtectedPayloadFailsClosedAndIsNotRepaired()
    {
        var root = CreateRoot();
        try
        {
            var store = CreateStore(root);
            var path = Path.Combine(root, "Store", "Agent", "credential.bin");
            await using var session = await store.OpenSessionAsync();
            await session.CreateAsync("credential.bin", Encoding.UTF8.GetBytes("valid-before-corruption"));
            var corrupted = Enumerable.Range(0, 64).Select(value => (byte)value).ToArray();
            await File.WriteAllBytesAsync(path, corrupted);

            try
            {
                await session.ReadAsync("credential.bin");
                Assert.Fail("Invalid DPAPI data must not be returned as credential plaintext.");
            }
            catch (WindowsCredentialStoreProtectionException)
            {
            }

            try
            {
                await session.RecoverAtomicWriteAsync("credential.bin");
                Assert.Fail("Corrupt committed data without a valid recovery artifact must fail closed.");
            }
            catch (WindowsCredentialStoreRecoveryRequiredException)
            {
            }

            CollectionAssert.AreEqual(corrupted, await File.ReadAllBytesAsync(path));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task ConcurrentReadersAndWritersSeeOnlyWholePayloads()
    {
        var root = CreateRoot();
        try
        {
            var store = CreateStore(root);
            var values = Enumerable.Range(0, 8)
                .Select(index => Encoding.UTF8.GetBytes(new string((char)('A' + index), 256)))
                .ToArray();
            await using (var initial = await store.OpenSessionAsync())
            {
                await initial.CreateAsync("credential.bin", values[0]);
            }

            var writes = values.Skip(1).Select(async value =>
            {
                await using var session = await store.OpenSessionAsync();
                await session.ReplaceAsync("credential.bin", value, preserveBackup: false);
            });
            var reads = Enumerable.Range(0, 16).Select(async _ =>
            {
                await using var session = await store.OpenSessionAsync();
                var payload = await session.ReadAsync("credential.bin");
                Assert.IsNotNull(payload);
                Assert.IsTrue(values.Any(value => value.AsSpan().SequenceEqual(payload)));
                CryptographicOperations.ZeroMemory(payload);
            });
            await Task.WhenAll(writes.Concat(reads));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task ProcessCrashDuringReplaceRecoversCommittedPayloadAfterRestart()
    {
        var root = CreateRoot();
        var dataDirectory = Path.Combine(root, "Store", "Agent");
        var readyName = "credential-ready-" + Guid.NewGuid().ToString("N");
        var continueName = "credential-continue-" + Guid.NewGuid().ToString("N");
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, readyName);
        using var continueEvent = new EventWaitHandle(false, EventResetMode.ManualReset, continueName);
        Process? process = null;
        try
        {
            var store = CreateStore(root);
            var original = Encoding.UTF8.GetBytes("before-restart");
            await using (var session = await store.OpenSessionAsync())
            {
                await session.CreateAsync("credential.bin", original);
            }

            process = StartProbe(
                "interrupted-replace",
                dataDirectory,
                LocalServiceSid.Value,
                "credential.bin",
                nameof(WindowsCredentialStoreFaultPoint.AfterReplace),
                readyName,
                continueName,
                "after-restart");
            Assert.IsTrue(ready.WaitOne(TimeSpan.FromSeconds(10)), "The child process did not reach the post-replace barrier.");
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            process.Dispose();
            process = null;

            var resultPath = Path.Combine(root, "recovery.hash");
            using var recovery = StartProbe(
                "recover-hash",
                dataDirectory,
                LocalServiceSid.Value,
                "credential.bin",
                resultPath);
            await recovery.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.AreEqual(0, recovery.ExitCode);
            var expected = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("after-restart")));
            Assert.AreEqual(expected, await File.ReadAllTextAsync(resultPath));
        }
        finally
        {
            if (process is not null)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
                process.Dispose();
            }

            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task ProcessCrashReleasesCrossProcessLockWithoutDeletingLockFile()
    {
        var root = CreateRoot();
        var dataDirectory = Path.Combine(root, "Store", "Agent");
        var readyName = "credential-lock-ready-" + Guid.NewGuid().ToString("N");
        var releaseName = "credential-lock-release-" + Guid.NewGuid().ToString("N");
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, readyName);
        using var release = new EventWaitHandle(false, EventResetMode.ManualReset, releaseName);
        Process? holder = null;
        try
        {
            holder = StartProbe("hold", dataDirectory, LocalServiceSid.Value, "credential.bin", readyName, releaseName);
            Assert.IsTrue(ready.WaitOne(TimeSpan.FromSeconds(10)), "The child process did not acquire the store lock.");
            var lockPath = Path.Combine(dataDirectory, "credential.lock");
            Assert.IsTrue(File.Exists(lockPath));

            holder.Kill(entireProcessTree: true);
            await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            holder.Dispose();
            holder = null;

            using var recovery = StartProbe(
                "write",
                dataDirectory,
                LocalServiceSid.Value,
                "credential.bin",
                "after-process-crash");
            await recovery.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.AreEqual(0, recovery.ExitCode);
            await using (var verify = await CreateStore(root).OpenSessionAsync())
            {
                var value = await verify.ReadAsync("credential.bin");
                Assert.IsNotNull(value);
                Assert.AreEqual("after-process-crash", Encoding.UTF8.GetString(value));
                CryptographicOperations.ZeroMemory(value);
            }

            Assert.IsTrue(File.Exists(lockPath));

            for (var restart = 0; restart < 3; restart++)
            {
                var expected = $"after-restart-{restart}";
                using var restartedWriter = StartProbe(
                    "write",
                    dataDirectory,
                    LocalServiceSid.Value,
                    "credential.bin",
                    expected);
                await restartedWriter.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
                Assert.AreEqual(0, restartedWriter.ExitCode);

                await using var verifyRestart = await CreateStore(root).OpenSessionAsync();
                var restartedValue = await verifyRestart.ReadAsync("credential.bin");
                Assert.IsNotNull(restartedValue);
                Assert.AreEqual(expected, Encoding.UTF8.GetString(restartedValue));
                CryptographicOperations.ZeroMemory(restartedValue);
            }
        }
        finally
        {
            if (holder is not null)
            {
                release.Set();
                holder.Kill(entireProcessTree: true);
                await holder.WaitForExitAsync();
                holder.Dispose();
            }

            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task ConcurrentProcessesSerializeLifecycleWrites()
    {
        var root = CreateRoot();
        var dataDirectory = Path.Combine(root, "Store", "Agent");
        var gateName = "credential-writers-gate-" + Guid.NewGuid().ToString("N");
        using var gate = new EventWaitHandle(false, EventResetMode.ManualReset, gateName);
        var startedNames = Enumerable.Range(0, 3)
            .Select(_ => "credential-writer-started-" + Guid.NewGuid().ToString("N"))
            .ToArray();
        var completedNames = Enumerable.Range(0, 3)
            .Select(_ => "credential-writer-completed-" + Guid.NewGuid().ToString("N"))
            .ToArray();
        var writerStarted = startedNames
            .Select(name => new EventWaitHandle(false, EventResetMode.ManualReset, name))
            .ToArray();
        var writerCompleted = completedNames
            .Select(name => new EventWaitHandle(false, EventResetMode.ManualReset, name))
            .ToArray();
        Process[]? writers = null;
        try
        {
            await using (var initial = await CreateStore(root).OpenSessionAsync())
            {
                await initial.CreateAsync("credential.bin", Encoding.UTF8.GetBytes("initial"));
            }

            writers = Enumerable.Range(0, 3)
                .Select(index => StartProbe(
                    "write-gated",
                    dataDirectory,
                    LocalServiceSid.Value,
                    "credential.bin",
                    startedNames[index],
                    gateName,
                    completedNames[index],
                    $"writer-{index}"))
                .ToArray();
            foreach (var started in writerStarted)
            {
                Assert.IsTrue(started.WaitOne(TimeSpan.FromSeconds(10)), "A competing writer did not reach the barrier.");
            }

            gate.Set();
            foreach (var writer in writers)
            {
                await writer.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
                Assert.AreEqual(0, writer.ExitCode);
            }

            Assert.IsTrue(writerCompleted.All(completed => completed.WaitOne(TimeSpan.FromSeconds(10))));
            await using var verify = await CreateStore(root).OpenSessionAsync();
            var result = await verify.ReadAsync("credential.bin");
            Assert.IsNotNull(result);
            Assert.IsTrue(new[] { "writer-0", "writer-1", "writer-2" }.Contains(Encoding.UTF8.GetString(result)));
            CryptographicOperations.ZeroMemory(result);
        }
        finally
        {
            gate.Set();
            if (writers is not null)
            {
                foreach (var writer in writers)
                {
                    if (!writer.HasExited)
                    {
                        writer.Kill(entireProcessTree: true);
                        await writer.WaitForExitAsync();
                    }

                    writer.Dispose();
                }
            }

            foreach (var started in writerStarted)
            {
                started.Dispose();
            }

            foreach (var completed in writerCompleted)
            {
                completed.Dispose();
            }

            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task SecondProcessWaitsForLiveLockOwnerThenCompletes()
    {
        var root = CreateRoot();
        var dataDirectory = Path.Combine(root, "Store", "Agent");
        var holderReadyName = "credential-holder-ready-" + Guid.NewGuid().ToString("N");
        var releaseHolderName = "credential-holder-release-" + Guid.NewGuid().ToString("N");
        var writerStartedName = "credential-writer-started-" + Guid.NewGuid().ToString("N");
        var writerCompletedName = "credential-writer-completed-" + Guid.NewGuid().ToString("N");
        using var holderReady = new EventWaitHandle(false, EventResetMode.ManualReset, holderReadyName);
        using var releaseHolder = new EventWaitHandle(false, EventResetMode.ManualReset, releaseHolderName);
        using var writerStarted = new EventWaitHandle(false, EventResetMode.ManualReset, writerStartedName);
        using var writerCompleted = new EventWaitHandle(false, EventResetMode.ManualReset, writerCompletedName);
        Process? holder = null;
        Process? writer = null;
        try
        {
            var store = CreateStore(root);
            await using (var initial = await store.OpenSessionAsync())
            {
                await initial.CreateAsync("credential.bin", Encoding.UTF8.GetBytes("initial"));
            }

            holder = StartProbe("hold", dataDirectory, LocalServiceSid.Value, "credential.bin", holderReadyName, releaseHolderName);
            Assert.IsTrue(holderReady.WaitOne(TimeSpan.FromSeconds(10)), "The holder did not acquire the store lock.");
            writer = StartProbe(
                "write-signaled",
                dataDirectory,
                LocalServiceSid.Value,
                "credential.bin",
                writerStartedName,
                writerCompletedName,
                "after-lock");
            Assert.IsTrue(writerStarted.WaitOne(TimeSpan.FromSeconds(10)), "The writer did not start.");
            Assert.IsFalse(writerCompleted.WaitOne(TimeSpan.FromMilliseconds(500)),
                "The writer completed while another process still owned the store lock.");

            releaseHolder.Set();
            await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.AreEqual(0, holder.ExitCode);
            await writer.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.AreEqual(0, writer.ExitCode);
            Assert.IsTrue(writerCompleted.WaitOne(TimeSpan.Zero));
        }
        finally
        {
            releaseHolder.Set();
            if (holder is not null)
            {
                if (!holder.HasExited)
                {
                    holder.Kill(entireProcessTree: true);
                    await holder.WaitForExitAsync();
                }

                holder.Dispose();
            }

            if (writer is not null)
            {
                if (!writer.HasExited)
                {
                    writer.Kill(entireProcessTree: true);
                    await writer.WaitForExitAsync();
                }

                writer.Dispose();
            }

            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public async Task LockWaitTimesOutAndCanBeCancelledWithoutReleasingLiveOwner()
    {
        var root = CreateRoot();
        var dataDirectory = Path.Combine(root, "Store", "Agent");
        var holderReadyName = "credential-timeout-holder-ready-" + Guid.NewGuid().ToString("N");
        var releaseHolderName = "credential-timeout-holder-release-" + Guid.NewGuid().ToString("N");
        using var holderReady = new EventWaitHandle(false, EventResetMode.ManualReset, holderReadyName);
        using var releaseHolder = new EventWaitHandle(false, EventResetMode.ManualReset, releaseHolderName);
        Process? holder = null;
        try
        {
            holder = StartProbe("hold", dataDirectory, LocalServiceSid.Value, "credential.bin", holderReadyName, releaseHolderName);
            Assert.IsTrue(holderReady.WaitOne(TimeSpan.FromSeconds(10)), "The holder did not acquire the store lock.");

            var timeoutStore = CreateStore(root, lockTimeout: TimeSpan.FromMilliseconds(300));
            var elapsed = Stopwatch.StartNew();
            try
            {
                await using var unexpectedSession = await timeoutStore.OpenSessionAsync();
                Assert.Fail("Lock contention must time out instead of opening a concurrent session.");
            }
            catch (WindowsCredentialStoreBusyException)
            {
            }

            Assert.IsTrue(elapsed.Elapsed >= TimeSpan.FromMilliseconds(200));
            Assert.IsTrue(elapsed.Elapsed < TimeSpan.FromSeconds(3));
            Assert.IsFalse(holder.HasExited, "A waiting process must not terminate the live lock owner.");

            using var cancellation = new CancellationTokenSource();
            var opening = CreateStore(root, lockTimeout: TimeSpan.FromSeconds(10))
                .OpenSessionAsync(cancellation.Token);
            cancellation.Cancel();
            try
            {
                await using var unexpectedSession = await opening.WaitAsync(TimeSpan.FromSeconds(3));
                Assert.Fail("A cancelled lock wait must not return a session.");
            }
            catch (OperationCanceledException)
            {
            }

            Assert.IsFalse(holder.HasExited, "Cancelling a waiter must not release the live lock owner.");
            releaseHolder.Set();
            await holder.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.AreEqual(0, holder.ExitCode);
        }
        finally
        {
            releaseHolder.Set();
            if (holder is not null)
            {
                if (!holder.HasExited)
                {
                    holder.Kill(entireProcessTree: true);
                    await holder.WaitForExitAsync();
                }

                holder.Dispose();
            }

            Directory.Delete(root, recursive: true);
        }
    }

    private static WindowsCredentialFileStore CreateStore(
        string root,
        Action<WindowsCredentialStoreFaultPoint>? faultInjector = null,
        TimeSpan? lockTimeout = null,
        string? serviceSid = null)
    {
        var options = new WindowsCredentialFileStoreOptions(
            Path.Combine(root, "Store", "Agent"),
            "credential.bin",
            serviceSid ?? LocalServiceSid.Value,
            lockTimeout: lockTimeout);
        return new WindowsCredentialFileStore(options, faultInjector);
    }

    private static string CreateRoot()
    {
        Assert.IsTrue(OperatingSystem.IsWindows(), "Windows DPAPI and ACL tests require Windows.");
        var root = Path.Combine(Path.GetTempPath(), "windows-credential-store-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static void AssertAcl(string path, bool isDirectory, FileSystemRights serviceRights)
    {
        FileSystemSecurity security = isDirectory
            ? new DirectoryInfo(path).GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access)
            : new FileInfo(path).GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
        var rules = security.GetAccessRules(true, true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .ToArray();
        var expectedSids = new[] { LocalServiceSid, SystemSid, AdministratorsSid };
        var expectedInheritance = isDirectory
            ? InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit
            : InheritanceFlags.None;
        Assert.IsTrue(security.AreAccessRulesProtected);
        Assert.AreEqual(3, rules.Length);
        foreach (var sid in expectedSids)
        {
            var rule = rules.Single(rule => rule.IdentityReference.Equals(sid));
            Assert.AreEqual(AccessControlType.Allow, rule.AccessControlType);
            Assert.IsFalse(rule.IsInherited);
            Assert.AreEqual(expectedInheritance, rule.InheritanceFlags);
            Assert.AreEqual(PropagationFlags.None, rule.PropagationFlags);
            Assert.AreEqual(sid.Equals(LocalServiceSid) ? serviceRights : FileSystemRights.FullControl, rule.FileSystemRights);
        }

        Assert.IsTrue(rules.All(rule => expectedSids.Any(sid => sid.Equals(rule.IdentityReference))));
    }

    private static Process StartProbe(params string[] args)
    {
        var startInfo = new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = AppContext.BaseDirectory
        };
        startInfo.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "CredentialStoreProbe", "WindowsCredentialStore.Probe.dll"));
        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        return Process.Start(startInfo) ?? throw new InvalidOperationException("The credential-store probe process did not start.");
    }
}
