using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using DirectPrintCloud.WindowsCredentialStore;

internal sealed class AcceptanceWorker(
    AcceptanceOptions options,
    IHostApplicationLifetime applicationLifetime) : BackgroundService
{
    private const string CredentialFileName = "credential.bin";
    private const string LocalServiceSid = "S-1-5-19";
    private static readonly byte[] InitialCredential = Encoding.UTF8.GetBytes("native-acceptance-before-replacement-v1");
    private static readonly byte[] PersistentCredential = Encoding.UTF8.GetBytes("native-acceptance-persistent-value-v1");

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        string? actualSid = null;
        try
        {
            actualSid = WindowsIdentity.GetCurrent().User?.Value;
            if (!string.Equals(actualSid, LocalServiceSid, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The acceptance service is not running as LocalService.");
            }

            File.WriteAllText(options.ServiceReadyPath, actualSid, Encoding.ASCII);

            WindowsCredentialFileSession? activeSession = null;
            var store = new WindowsCredentialFileStore(
                new WindowsCredentialFileStoreOptions(options.DataDirectory, CredentialFileName, LocalServiceSid),
                point =>
                {
                    if (point == WindowsCredentialStoreFaultPoint.BeforeReplace)
                    {
                        HoldForTemporaryFileAclReadback(activeSession
                            ?? throw new InvalidOperationException("The credential session is not open."));
                    }
                });

            await using var session = await store.OpenSessionAsync(stoppingToken);
            activeSession = session;
            await session.RecoverAtomicWriteAsync(CredentialFileName, stoppingToken);
            session.VerifyFileSecurity("credential.lock");

            var existing = await session.ReadAsync(CredentialFileName, stoppingToken);
            var backupName = (string?)null;
            string operation;
            if (existing is null)
            {
                operation = "initial-write-and-atomic-replacement";
                await session.CreateAsync(CredentialFileName, InitialCredential, stoppingToken);
                backupName = await session.ReplaceAsync(
                    CredentialFileName,
                    PersistentCredential,
                    preserveBackup: true,
                    stoppingToken);
                if (backupName is null)
                {
                    throw new InvalidDataException("Atomic replacement did not retain its verification backup.");
                }

                session.VerifyFileSecurity(backupName);
                var previous = await session.ReadAsync(backupName, stoppingToken);
                try
                {
                    if (previous is null || !CryptographicOperations.FixedTimeEquals(previous, InitialCredential))
                    {
                        throw new InvalidDataException("The protected backup did not preserve the prior credential.");
                    }
                }
                finally
                {
                    if (previous is not null)
                    {
                        CryptographicOperations.ZeroMemory(previous);
                    }
                }
            }
            else
            {
                operation = "service-restart-readback";
                try
                {
                    if (!CryptographicOperations.FixedTimeEquals(existing, PersistentCredential))
                    {
                        throw new InvalidDataException("The credential changed across the LocalService restart.");
                    }
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(existing);
                }
            }

            var restored = await session.ReadAsync(CredentialFileName, stoppingToken);
            try
            {
                if (restored is null || !CryptographicOperations.FixedTimeEquals(restored, PersistentCredential))
                {
                    throw new InvalidDataException("The protected credential did not round-trip.");
                }
            }
            finally
            {
                if (restored is not null)
                {
                    CryptographicOperations.ZeroMemory(restored);
                }
            }

            var encrypted = await File.ReadAllBytesAsync(
                Path.Combine(options.DataDirectory, CredentialFileName),
                stoppingToken);
            var plaintextAtRest = Contains(encrypted, PersistentCredential);
            CryptographicOperations.ZeroMemory(encrypted);
            if (plaintextAtRest)
            {
                throw new InvalidDataException("The credential payload was found unprotected at rest.");
            }

            var remainingArtifacts = session.EnumerateFiles()
                .Where(name => Path.GetExtension(name) is ".tmp" or ".bad")
                .ToArray();
            if (remainingArtifacts.Length != 0)
            {
                throw new InvalidDataException("Unexpected temporary or quarantine files remain.");
            }

            if (operation == "service-restart-readback")
            {
                foreach (var backup in session.EnumerateFiles()
                    .Where(name => Path.GetExtension(name).Equals(".bak", StringComparison.OrdinalIgnoreCase)))
                {
                    session.VerifyFileSecurity(backup);
                    await session.DeleteAsync(backup, stoppingToken);
                }

                var finalFiles = session.EnumerateFiles()
                    .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                if (!finalFiles.SequenceEqual(
                    new[] { "credential.bin", "credential.lock" },
                    StringComparer.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("Unexpected managed files remain after restart recovery.");
                }
            }

            session.VerifyFileSecurity(CredentialFileName);
            session.VerifyFileSecurity("credential.lock");
            var result = new
            {
                status = "PASS",
                operation,
                actualSid,
                dpapiScope = "LocalMachine",
                credentialRoundTrip = true,
                credentialAtRestContainsPlaintext = false,
                backupName,
                backupVerified = backupName is not null,
                temporaryAclReadback = operation == "initial-write-and-atomic-replacement",
                remainingFiles = session.EnumerateFiles().OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            };
            await WriteResultAsync(result, stoppingToken);
        }
        catch (Exception exception)
        {
            await WriteResultAsync(new
            {
                status = "FAIL",
                actualSid,
                errorType = exception.GetType().Name
            }, CancellationToken.None);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(InitialCredential);
            CryptographicOperations.ZeroMemory(PersistentCredential);
            applicationLifetime.StopApplication();
        }
    }

    private void HoldForTemporaryFileAclReadback(WindowsCredentialFileSession session)
    {
        var temporaryFiles = Directory.EnumerateFiles(options.DataDirectory, "credential.*.tmp")
            .Select(Path.GetFileName)
            .Where(name => name is not null)
            .ToArray();
        if (temporaryFiles.Length != 1)
        {
            throw new InvalidDataException("Expected exactly one protected temporary file during replacement.");
        }

        session.VerifyFileSecurity(temporaryFiles[0]!);
        File.WriteAllText(options.TemporaryReadyPath, "ready", Encoding.ASCII);

        var releaseDirectory = Path.GetDirectoryName(options.TemporaryReleasePath)
            ?? throw new InvalidOperationException("The temporary release marker has no directory.");
        using var releaseSignal = new ManualResetEventSlim(File.Exists(options.TemporaryReleasePath));
        using var watcher = new FileSystemWatcher(releaseDirectory, Path.GetFileName(options.TemporaryReleasePath))
        {
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.CreationTime
        };
        FileSystemEventHandler signal = (_, _) => releaseSignal.Set();
        watcher.Created += signal;
        watcher.Renamed += (_, _) => releaseSignal.Set();
        watcher.EnableRaisingEvents = true;
        if (File.Exists(options.TemporaryReleasePath))
        {
            releaseSignal.Set();
        }

        if (!releaseSignal.Wait(TimeSpan.FromSeconds(30)))
        {
            throw new TimeoutException("Timed out waiting for temporary-file ACL readback.");
        }
    }

    private async Task WriteResultAsync(object result, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(result, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });
        await File.WriteAllTextAsync(options.ResultPath, json, Encoding.UTF8, cancellationToken);
    }

    private static bool Contains(ReadOnlySpan<byte> source, ReadOnlySpan<byte> value) =>
        !value.IsEmpty && source.IndexOf(value) >= 0;
}
