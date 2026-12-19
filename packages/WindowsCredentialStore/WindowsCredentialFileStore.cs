using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Threading;

namespace DirectPrintCloud.WindowsCredentialStore;

public sealed class WindowsCredentialFileStoreOptions
{
    public WindowsCredentialFileStoreOptions(
        string directoryPath,
        string primaryFileName,
        string serviceSid,
        int maximumPayloadBytes = 1024 * 1024,
        TimeSpan? lockTimeout = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(primaryFileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(serviceSid);
        if (maximumPayloadBytes is < 1 or > 16 * 1024 * 1024)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumPayloadBytes));
        }

        DirectoryPath = Path.GetFullPath(directoryPath);
        PrimaryFileName = ValidateFileName(primaryFileName);
        ServiceIdentity = new SecurityIdentifier(serviceSid);
        MaximumPayloadBytes = maximumPayloadBytes;
        LockTimeout = lockTimeout ?? TimeSpan.FromSeconds(10);
        if (LockTimeout <= TimeSpan.Zero || LockTimeout > TimeSpan.FromMinutes(2))
        {
            throw new ArgumentOutOfRangeException(nameof(lockTimeout));
        }
    }

    public string DirectoryPath { get; }
    public string PrimaryFileName { get; }
    public SecurityIdentifier ServiceIdentity { get; }
    public int MaximumPayloadBytes { get; }
    public TimeSpan LockTimeout { get; }

    internal static string ValidateFileName(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        if (fileName is "." or ".."
            || fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || fileName.Contains(Path.DirectorySeparatorChar)
            || fileName.Contains(Path.AltDirectorySeparatorChar)
            || !string.Equals(fileName, Path.GetFileName(fileName), StringComparison.Ordinal))
        {
            throw new ArgumentException("A single safe file name is required.", nameof(fileName));
        }

        return fileName;
    }
}

public sealed class WindowsCredentialFileStore
{
    private readonly string _directoryPath;
    private readonly string _parentDirectoryPath;
    private readonly string _lockPath;
    private readonly WindowsCredentialFileStoreOptions _options;
    private readonly Action<WindowsCredentialStoreFaultPoint>? _faultInjector;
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

    public WindowsCredentialFileStore(WindowsCredentialFileStoreOptions options)
        : this(options, null)
    {
    }

    internal WindowsCredentialFileStore(
        WindowsCredentialFileStoreOptions options,
        Action<WindowsCredentialStoreFaultPoint>? faultInjector)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _faultInjector = faultInjector;
        _directoryPath = options.DirectoryPath;
        _parentDirectoryPath = Directory.GetParent(_directoryPath)?.FullName
            ?? throw new ArgumentException("The credential directory must have a parent directory.", nameof(options));
        _lockPath = Path.Combine(_directoryPath, GetPrefix(options.PrimaryFileName) + ".lock");
    }

    public async Task<WindowsCredentialFileSession> OpenSessionAsync(CancellationToken cancellationToken = default)
    {
        EnsureWindows();
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            EnsureSecureDirectory();
            var lockStream = await AcquireLockAsync(cancellationToken);
            try
            {
                VerifyFileSecurity(Path.GetFileName(_lockPath), CredentialFileRights);
                EnsureLockStateRecord(lockStream);
                return new WindowsCredentialFileSession(this, lockStream);
            }
            catch
            {
                await lockStream.DisposeAsync();
                throw;
            }
        }
        catch (WindowsCredentialStoreException)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            throw new WindowsCredentialStoreUnavailableException(exception);
        }
    }

    internal int MaximumPayloadBytes => _options.MaximumPayloadBytes;
    internal string DirectoryPath => _directoryPath;
    internal string PrimaryFileName => _options.PrimaryFileName;
    internal string Prefix => GetPrefix(_options.PrimaryFileName);

    internal string GetPath(string fileName)
    {
        ValidateManagedFileName(fileName);
        return Path.Combine(_directoryPath, fileName);
    }

    internal async Task<byte[]?> ReadAsync(string fileName, CancellationToken cancellationToken)
    {
        var path = GetPath(fileName);
        if (!File.Exists(path))
        {
            return null;
        }

        VerifyFileSecurity(fileName, CredentialFileRights);
        var info = new FileInfo(path);
        if (info.Length is <= 0 or > 16 * 1024 * 1024)
        {
            throw new WindowsCredentialStoreCorruptException();
        }

        var encrypted = await File.ReadAllBytesAsync(path, cancellationToken);
        try
        {
            var plaintext = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.LocalMachine);
            if (plaintext.Length > _options.MaximumPayloadBytes)
            {
                CryptographicOperations.ZeroMemory(plaintext);
                throw new WindowsCredentialStoreCorruptException();
            }

            return plaintext;
        }
        catch (CryptographicException exception)
        {
            throw new WindowsCredentialStoreProtectionException(exception);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(encrypted);
        }
    }

    internal async Task<string?> WriteAtomicAsync(
        string fileName,
        ReadOnlyMemory<byte> payload,
        bool createOnly,
        bool preserveBackup,
        FileStream lockStream,
        CancellationToken cancellationToken)
    {
        ValidatePayload(payload.Length);
        var targetPath = GetPath(fileName);
        if (File.Exists(targetPath))
        {
            VerifyFileSecurity(fileName, CredentialFileRights);
            if (createOnly)
            {
                throw new WindowsCredentialStoreAlreadyExistsException();
            }
        }
        else if (!createOnly && !string.Equals(fileName, _options.PrimaryFileName, StringComparison.OrdinalIgnoreCase))
        {
            throw new WindowsCredentialStoreUnavailableException();
        }

        var plaintext = payload.ToArray();
        byte[] encrypted;
        try
        {
            encrypted = ProtectedData.Protect(plaintext, null, DataProtectionScope.LocalMachine);
        }
        catch (CryptographicException exception)
        {
            CryptographicOperations.ZeroMemory(plaintext);
            throw new WindowsCredentialStoreProtectionException(exception);
        }
        catch
        {
            CryptographicOperations.ZeroMemory(plaintext);
            throw;
        }

        var temporaryName = $"{Prefix}.{Guid.NewGuid():N}.tmp";
        var temporaryPath = GetPath(temporaryName);
        string? backupName = null;
        var commitStarted = false;
        try
        {
            await WriteProtectedTemporaryFileAsync(temporaryName, encrypted, plaintext, cancellationToken);
            if (!File.Exists(targetPath))
            {
                commitStarted = true;
                try
                {
                    File.Move(temporaryPath, targetPath);
                }
                catch (IOException) when (File.Exists(targetPath) && createOnly)
                {
                    throw new WindowsCredentialStoreAlreadyExistsException();
                }
            }
            else
            {
                backupName = $"{Prefix}.{Guid.NewGuid():N}.bak";
                commitStarted = true;
                _faultInjector?.Invoke(WindowsCredentialStoreFaultPoint.BeforeReplace);
                File.Replace(
                    temporaryPath,
                    targetPath,
                    GetPath(backupName),
                    ignoreMetadataErrors: false);
                _faultInjector?.Invoke(WindowsCredentialStoreFaultPoint.AfterReplace);
                VerifyFileSecurity(backupName, CredentialFileRights);
            }

            await VerifyPayloadAtPathAsync(fileName, plaintext, cancellationToken);
            VerifyFileSecurity(fileName, CredentialFileRights);
            if (!preserveBackup && backupName is not null)
            {
                File.Delete(GetPath(backupName));
                backupName = null;
            }

            return backupName;
        }
        catch (WindowsCredentialStoreException)
        {
            if (commitStarted)
            {
                MarkIndeterminate(lockStream);
            }

            throw;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            if (commitStarted)
            {
                MarkIndeterminate(lockStream);
            }

            throw new WindowsCredentialStoreUnavailableException(exception);
        }
        finally
        {
            try
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(encrypted);
                CryptographicOperations.ZeroMemory(plaintext);
            }
        }
    }

    internal async Task RecoverAtomicWriteAsync(
        string fileName,
        FileStream lockStream,
        CancellationToken cancellationToken)
    {
        var targetPath = GetPath(fileName);
        var artifacts = EnumerateManagedArtifacts().ToArray();
        foreach (var artifact in artifacts)
        {
            VerifyFileSecurity(artifact, CredentialFileRights);
        }

        var files = EnumerateFiles();
        if (files.Any(name => Path.GetExtension(name).Equals(".pending", StringComparison.OrdinalIgnoreCase))
            || artifacts.Any(name => !IsKnownAtomicArtifact(name)))
        {
            throw new WindowsCredentialStoreRecoveryRequiredException();
        }

        var targetIsValid = await IsValidPayloadAsync(fileName, cancellationToken);
        var backups = artifacts
            .Where(name => Path.GetExtension(name).Equals(".bak", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var temporaries = artifacts
            .Where(name => Path.GetExtension(name).Equals(".tmp", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        if (!File.Exists(targetPath) && artifacts.Length == 0)
        {
            if (IsIndeterminate(lockStream))
            {
                throw new WindowsCredentialStoreRecoveryRequiredException();
            }

            ClearIndeterminateState(lockStream);
            return;
        }

        if (!targetIsValid)
        {
            var validBackups = new List<string>();
            foreach (var backup in backups)
            {
                if (await IsValidPayloadAsync(backup, cancellationToken))
                {
                    validBackups.Add(backup);
                }
            }

            if (validBackups.Count == 1)
            {
                var backupPath = GetPath(validBackups[0]);
                if (File.Exists(targetPath))
                {
                    var quarantineName = $"{Prefix}.{Guid.NewGuid():N}.bad";
                    var quarantinePath = GetPath(quarantineName);
                    File.Replace(backupPath, targetPath, quarantinePath, ignoreMetadataErrors: false);
                    VerifyFileSecurity(quarantineName, CredentialFileRights);
                    File.Delete(quarantinePath);
                }
                else
                {
                    File.Move(backupPath, targetPath);
                }

                targetIsValid = await IsValidPayloadAsync(fileName, cancellationToken);
            }
            else if (!File.Exists(targetPath) && validBackups.Count == 0 && temporaries.Length == 1
                && await IsValidPayloadAsync(temporaries[0], cancellationToken))
            {
                File.Move(GetPath(temporaries[0]), targetPath);
                targetIsValid = await IsValidPayloadAsync(fileName, cancellationToken);
            }
        }

        if (!targetIsValid)
        {
            throw new WindowsCredentialStoreRecoveryRequiredException();
        }

        foreach (var artifact in EnumerateManagedArtifacts())
        {
            VerifyFileSecurity(artifact, CredentialFileRights);
            File.Delete(GetPath(artifact));
        }

        ClearIndeterminateState(lockStream);
    }

    internal async Task CompleteCoordinatedTransactionAsync(
        string fileName,
        WindowsCredentialStoreTransactionOutcome expectedOutcome,
        FileStream lockStream,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.Equals(fileName, _options.PrimaryFileName, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Only the configured primary file can complete a transaction.", nameof(fileName));
        }

        var targetPath = GetPath(fileName);
        var unexpectedFiles = EnumerateFiles()
            .Where(name => !string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(name, Path.GetFileName(_lockPath), StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (unexpectedFiles.Length > 0)
        {
            throw new WindowsCredentialStoreRecoveryRequiredException();
        }

        switch (expectedOutcome)
        {
            case WindowsCredentialStoreTransactionOutcome.ProtectedPayloadPresent:
                if (!await IsValidPayloadAsync(fileName, cancellationToken))
                {
                    throw new WindowsCredentialStoreRecoveryRequiredException();
                }

                break;
            case WindowsCredentialStoreTransactionOutcome.PayloadAbsent:
                if (File.Exists(targetPath))
                {
                    throw new WindowsCredentialStoreRecoveryRequiredException();
                }

                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(expectedOutcome));
        }

        ClearIndeterminateState(lockStream);
    }

    internal async Task DeleteAsync(string fileName, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = GetPath(fileName);
        if (File.Exists(path))
        {
            VerifyFileSecurity(fileName, CredentialFileRights);
            File.Delete(path);
        }

        await Task.CompletedTask;
    }

    internal async Task MoveAsync(string sourceFileName, string destinationFileName, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var sourcePath = GetPath(sourceFileName);
        var destinationPath = GetPath(destinationFileName);
        if (!File.Exists(sourcePath))
        {
            return;
        }

        VerifyFileSecurity(sourceFileName, CredentialFileRights);
        if (File.Exists(destinationPath))
        {
            throw new WindowsCredentialStoreAlreadyExistsException();
        }

        File.Move(sourcePath, destinationPath);
        VerifyFileSecurity(destinationFileName, CredentialFileRights);
        await Task.CompletedTask;
    }

    internal IReadOnlyList<string> EnumerateFiles()
    {
        if (!Directory.Exists(_directoryPath))
        {
            return [];
        }

        var files = new List<string>();
        foreach (var path in Directory.EnumerateFileSystemEntries(_directoryPath))
        {
            var name = Path.GetFileName(path);
            RejectReparsePoint(path);
            if (Directory.Exists(path))
            {
                throw new WindowsCredentialStoreRecoveryRequiredException();
            }

            VerifyFileSecurity(name, CredentialFileRights);
            files.Add(name);
        }

        return files;
    }

    internal void VerifyFileSecurity(string fileName, FileSystemRights expectedRights)
    {
        var path = GetPath(fileName);
        if (!File.Exists(path))
        {
            throw new WindowsCredentialStoreAclException();
        }

        RejectReparsePoint(path);
        var security = new FileInfo(path).GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
        VerifySecurityDescriptor(
            security,
            security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToArray(),
            isDirectory: false,
            isParent: false,
            expectedFileRights: expectedRights);
    }

    internal bool IsIndeterminate(FileStream lockStream)
    {
        if (lockStream.Length != 1)
        {
            throw new WindowsCredentialStoreRecoveryRequiredException();
        }

        lockStream.Position = 0;
        var state = lockStream.ReadByte();
        lockStream.Position = 0;
        return state != 0;
    }

    internal void MarkIndeterminate(FileStream lockStream) => WriteLockState(lockStream, 1);

    private void ClearIndeterminateState(FileStream lockStream)
    {
        VerifyFileSecurity(Path.GetFileName(_lockPath), CredentialFileRights);
        WriteLockState(lockStream, 0);
    }

    private static void WriteLockState(FileStream lockStream, byte state)
    {
        lockStream.Position = 0;
        lockStream.WriteByte(state);
        lockStream.SetLength(1);
        lockStream.Flush(flushToDisk: true);
        lockStream.Position = 0;
    }

    private async Task<FileStream> AcquireLockAsync(CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        Exception? lastLockException = null;
        var lockName = Path.GetFileName(_lockPath);
        while (stopwatch.Elapsed < _options.LockTimeout)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (File.Exists(_lockPath))
                {
                    RejectReparsePoint(_lockPath);
                    return new FileStream(_lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.WriteThrough);
                }

                try
                {
                    return new FileInfo(_lockPath).Create(
                        FileMode.CreateNew,
                        CredentialFileRights,
                        FileShare.None,
                        1,
                        FileOptions.WriteThrough,
                        CreateFileSecurity());
                }
                catch (IOException exception) when (File.Exists(_lockPath))
                {
                    lastLockException = exception;
                }
            }
            catch (IOException exception)
            {
                lastLockException = exception;
            }

            var remaining = _options.LockTimeout - stopwatch.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                break;
            }

            await Task.Delay(remaining < TimeSpan.FromMilliseconds(40)
                ? remaining
                : TimeSpan.FromMilliseconds(40), cancellationToken);
        }

        throw new WindowsCredentialStoreBusyException(lastLockException);
    }

    private void EnsureLockStateRecord(FileStream stream)
    {
        VerifyFileSecurity(Path.GetFileName(_lockPath), CredentialFileRights);
        if (stream.Length == 0)
        {
            stream.Position = 0;
            stream.WriteByte(0);
            stream.Flush(flushToDisk: true);
            stream.Position = 0;
            return;
        }

        if (stream.Length != 1)
        {
            throw new WindowsCredentialStoreRecoveryRequiredException();
        }
    }

    private async Task WriteProtectedTemporaryFileAsync(
        string temporaryName,
        byte[] encrypted,
        byte[] expectedPlaintext,
        CancellationToken cancellationToken)
    {
        var path = GetPath(temporaryName);
        await using (var stream = new FileInfo(path).Create(
            FileMode.CreateNew,
            CredentialFileRights,
            FileShare.None,
            4096,
            FileOptions.Asynchronous | FileOptions.WriteThrough,
            CreateFileSecurity()))
        {
            VerifyFileSecurity(temporaryName, CredentialFileRights);
            _faultInjector?.Invoke(WindowsCredentialStoreFaultPoint.BeforePayloadWrite);
            await stream.WriteAsync(encrypted, cancellationToken);
            _faultInjector?.Invoke(WindowsCredentialStoreFaultPoint.BeforeFlush);
            await stream.FlushAsync(cancellationToken);
            stream.Flush(flushToDisk: true);
        }

        _faultInjector?.Invoke(WindowsCredentialStoreFaultPoint.BeforeWrittenPayloadVerification);
        await VerifyPayloadAtPathAsync(temporaryName, expectedPlaintext, cancellationToken);
    }

    private async Task VerifyPayloadAtPathAsync(string fileName, byte[] expectedPlaintext, CancellationToken cancellationToken)
    {
        var actual = await ReadAsync(fileName, cancellationToken)
            ?? throw new WindowsCredentialStoreRecoveryRequiredException();
        try
        {
            if (!CryptographicOperations.FixedTimeEquals(actual, expectedPlaintext))
            {
                throw new WindowsCredentialStoreRecoveryRequiredException();
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(actual);
        }
    }

    private async Task<bool> IsValidPayloadAsync(string fileName, CancellationToken cancellationToken)
    {
        try
        {
            var value = await ReadAsync(fileName, cancellationToken);
            if (value is null)
            {
                return false;
            }

            CryptographicOperations.ZeroMemory(value);
            return true;
        }
        catch (WindowsCredentialStoreProtectionException)
        {
            return false;
        }
        catch (WindowsCredentialStoreCorruptException)
        {
            return false;
        }
    }

    private IEnumerable<string> EnumerateManagedArtifacts()
    {
        foreach (var name in EnumerateFiles())
        {
            if (!string.Equals(name, _options.PrimaryFileName, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(name, Path.GetFileName(_lockPath), StringComparison.OrdinalIgnoreCase))
            {
                yield return name;
            }
        }
    }

    private bool IsKnownAtomicArtifact(string fileName)
    {
        var prefix = Prefix + ".";
        if (!fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var extension = Path.GetExtension(fileName);
        if (!(extension.Equals(".tmp", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".bak", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".bad", StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var identifier = fileName[prefix.Length..^extension.Length];
        return identifier.Length == 32 && Guid.TryParseExact(identifier, "N", out _);
    }

    private void EnsureSecureDirectory()
    {
        EnsureDirectory(_parentDirectoryPath, isParent: true);
        EnsureDirectory(_directoryPath, isParent: false);
    }

    private void EnsureDirectory(string path, bool isParent)
    {
        if (!Directory.Exists(path))
        {
            try
            {
                new DirectoryInfo(path).Create(CreateDirectorySecurity(isParent));
            }
            catch (IOException) when (Directory.Exists(path))
            {
            }
        }

        VerifyDirectorySecurity(path, isParent);
    }

    private DirectorySecurity CreateDirectorySecurity(bool isParent)
    {
        var security = new DirectorySecurity();
        security.SetOwner(GetSafeOwnerSid());
        security.SetAccessRuleProtection(true, false);
        var inheritance = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        AddExpectedRules(security, isDirectory: true, isParent, null, inheritance);
        return security;
    }

    private FileSecurity CreateFileSecurity()
    {
        var security = new FileSecurity();
        security.SetOwner(GetSafeOwnerSid());
        security.SetAccessRuleProtection(true, false);
        AddExpectedRules(security, isDirectory: false, isParent: false, CredentialFileRights, InheritanceFlags.None);
        return security;
    }

    private void AddExpectedRules(
        FileSystemSecurity security,
        bool isDirectory,
        bool isParent,
        FileSystemRights? fileRights,
        InheritanceFlags inheritance)
    {
        var serviceRights = isDirectory
            ? isParent ? ParentDirectoryRights : CredentialDirectoryRights
            : fileRights ?? CredentialFileRights;
        var rules = GetExpectedRules(serviceRights);
        foreach (var (sid, rights) in rules)
        {
            security.AddAccessRule(new FileSystemAccessRule(
                sid,
                rights,
                inheritance,
                PropagationFlags.None,
                AccessControlType.Allow));
        }
    }

    private void VerifyDirectorySecurity(string path, bool isParent)
    {
        RejectReparsePoint(path);
        var security = new DirectoryInfo(path).GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
        VerifySecurityDescriptor(
            security,
            security.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToArray(),
            isDirectory: true,
            isParent);
    }

    private void VerifySecurityDescriptor(
        FileSystemSecurity security,
        IReadOnlyCollection<FileSystemAccessRule> rules,
        bool isDirectory,
        bool isParent,
        FileSystemRights? expectedFileRights = null)
    {
        var serviceRights = isDirectory
            ? isParent ? ParentDirectoryRights : CredentialDirectoryRights
            : expectedFileRights ?? CredentialFileRights;
        var expectedRules = GetExpectedRules(serviceRights);
        var expectedOwner = _options.ServiceIdentity;
        var owner = security.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;
        var minimumRuleCount = expectedRules.Keys.Count;
        if (owner is null
            || !(owner.Equals(expectedOwner) || owner.Equals(SystemSid) || owner.Equals(AdministratorsSid))
            || !security.AreAccessRulesProtected
            || rules.Count != minimumRuleCount)
        {
            throw new WindowsCredentialStoreAclException();
        }

        var inheritance = isDirectory
            ? InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit
            : InheritanceFlags.None;
        foreach (var pair in expectedRules)
        {
            var matches = rules.Where(rule => rule.IdentityReference.Equals(pair.Key)).ToArray();
            if (matches.Length != 1
                || matches[0].AccessControlType != AccessControlType.Allow
                || matches[0].FileSystemRights != pair.Value
                || matches[0].InheritanceFlags != inheritance
                || matches[0].PropagationFlags != PropagationFlags.None
                || matches[0].IsInherited)
            {
                throw new WindowsCredentialStoreAclException();
            }
        }
    }

    private Dictionary<SecurityIdentifier, FileSystemRights> GetExpectedRules(FileSystemRights serviceRights)
    {
        var rules = new Dictionary<SecurityIdentifier, FileSystemRights>();
        AddRule(_options.ServiceIdentity, serviceRights);
        AddRule(SystemSid, FileSystemRights.FullControl);
        AddRule(AdministratorsSid, FileSystemRights.FullControl);
        return rules;

        void AddRule(SecurityIdentifier sid, FileSystemRights rights)
        {
            rules[sid] = rules.TryGetValue(sid, out var currentRights)
                ? currentRights | rights
                : rights;
        }
    }

    private void ValidateManagedFileName(string fileName)
    {
        WindowsCredentialFileStoreOptions.ValidateFileName(fileName);
        var prefix = Prefix + ".";
        if (!string.Equals(fileName, _options.PrimaryFileName, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(fileName, Path.GetFileName(_lockPath), StringComparison.OrdinalIgnoreCase)
            && !fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("The file is outside the configured credential namespace.", nameof(fileName));
        }
    }

    private SecurityIdentifier GetSafeOwnerSid()
    {
        var current = WindowsIdentity.GetCurrent();
        var currentSid = current.User;
        if (currentSid is null)
        {
            throw new WindowsCredentialStoreAclException();
        }

        if (currentSid.Equals(_options.ServiceIdentity))
        {
            return currentSid;
        }

        if (currentSid.Equals(SystemSid) || currentSid.Equals(AdministratorsSid))
        {
            return currentSid;
        }

        if (new WindowsPrincipal(current).IsInRole(AdministratorsSid))
        {
            return AdministratorsSid;
        }

        return currentSid;
    }

    private void ValidatePayload(int length)
    {
        if (length is < 1 || length > _options.MaximumPayloadBytes)
        {
            throw new ArgumentOutOfRangeException(
                nameof(length),
                "The credential payload must be non-empty and within the configured limit.");
        }
    }

    private static string GetPrefix(string primaryFileName) => Path.GetFileNameWithoutExtension(primaryFileName);

    private static void RejectReparsePoint(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
        {
            throw new WindowsCredentialStoreAclException();
        }
    }

    private static void EnsureWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows DPAPI credential storage is supported only on Windows.");
        }
    }
}

internal enum WindowsCredentialStoreFaultPoint
{
    BeforePayloadWrite,
    BeforeFlush,
    BeforeWrittenPayloadVerification,
    BeforeReplace,
    AfterReplace
}

public sealed class WindowsCredentialFileSession : IAsyncDisposable
{
    private readonly WindowsCredentialFileStore _store;
    private readonly FileStream _lockStream;
    private int _disposed;

    internal WindowsCredentialFileSession(WindowsCredentialFileStore store, FileStream lockStream)
    {
        _store = store;
        _lockStream = lockStream;
    }

    public bool IsIndeterminate()
    {
        EnsureOpen();
        return _store.IsIndeterminate(_lockStream);
    }

    public void MarkIndeterminate()
    {
        EnsureOpen();
        _store.MarkIndeterminate(_lockStream);
    }

    public IReadOnlyList<string> EnumerateFiles()
    {
        EnsureOpen();
        return _store.EnumerateFiles();
    }

    public void VerifyFileSecurity(string fileName)
    {
        EnsureOpen();
        _store.VerifyFileSecurity(fileName, FileSystemRights.ReadData
            | FileSystemRights.WriteData
            | FileSystemRights.AppendData
            | FileSystemRights.ReadAttributes
            | FileSystemRights.WriteAttributes
            | FileSystemRights.ReadExtendedAttributes
            | FileSystemRights.WriteExtendedAttributes
            | FileSystemRights.ReadPermissions
            | FileSystemRights.Delete
            | FileSystemRights.Synchronize);
    }

    public Task<byte[]?> ReadAsync(string fileName, CancellationToken cancellationToken = default)
    {
        EnsureOpen();
        return _store.ReadAsync(fileName, cancellationToken);
    }

    public Task CreateAsync(string fileName, ReadOnlyMemory<byte> payload, CancellationToken cancellationToken = default)
    {
        EnsureOpen();
        return _store.WriteAtomicAsync(
            fileName, payload, createOnly: true, preserveBackup: false, _lockStream, cancellationToken);
    }

    public Task<string?> ReplaceAsync(
        string fileName,
        ReadOnlyMemory<byte> payload,
        bool preserveBackup,
        CancellationToken cancellationToken = default)
    {
        EnsureOpen();
        return _store.WriteAtomicAsync(fileName, payload, createOnly: false, preserveBackup, _lockStream, cancellationToken);
    }

    public Task RecoverAtomicWriteAsync(string fileName, CancellationToken cancellationToken = default)
    {
        EnsureOpen();
        return _store.RecoverAtomicWriteAsync(fileName, _lockStream, cancellationToken);
    }

    public Task CompleteCoordinatedTransactionAsync(
        string fileName,
        WindowsCredentialStoreTransactionOutcome expectedOutcome,
        CancellationToken cancellationToken = default)
    {
        EnsureOpen();
        return _store.CompleteCoordinatedTransactionAsync(
            fileName,
            expectedOutcome,
            _lockStream,
            cancellationToken);
    }

    public Task DeleteAsync(string fileName, CancellationToken cancellationToken = default)
    {
        EnsureOpen();
        return _store.DeleteAsync(fileName, cancellationToken);
    }

    public Task MoveAsync(string sourceFileName, string destinationFileName, CancellationToken cancellationToken = default)
    {
        EnsureOpen();
        return _store.MoveAsync(sourceFileName, destinationFileName, cancellationToken);
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            return _lockStream.DisposeAsync();
        }

        return ValueTask.CompletedTask;
    }

    private void EnsureOpen() => ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
}

public enum WindowsCredentialStoreTransactionOutcome
{
    ProtectedPayloadPresent,
    PayloadAbsent
}

public class WindowsCredentialStoreException : Exception
{
    public WindowsCredentialStoreException(string message, Exception? innerException = null)
        : base(message, innerException)
    {
    }
}

public sealed class WindowsCredentialStoreUnavailableException(Exception? innerException = null)
    : WindowsCredentialStoreException("The credential store is unavailable.", innerException);

public sealed class WindowsCredentialStoreAclException(Exception? innerException = null)
    : WindowsCredentialStoreException("The credential store ACL is invalid or unavailable.", innerException);

public sealed class WindowsCredentialStoreProtectionException(Exception? innerException = null)
    : WindowsCredentialStoreException("The credential payload could not be protected or unprotected by Windows DPAPI.", innerException);

public sealed class WindowsCredentialStoreCorruptException()
    : WindowsCredentialStoreException("The stored credential payload is corrupt.");

public sealed class WindowsCredentialStoreRecoveryRequiredException()
    : WindowsCredentialStoreException("The credential store requires explicit recovery.");

public sealed class WindowsCredentialStoreBusyException(Exception? innerException = null)
    : WindowsCredentialStoreException("The credential store is busy.", innerException);

public sealed class WindowsCredentialStoreAlreadyExistsException()
    : WindowsCredentialStoreException("A credential file already exists.");
