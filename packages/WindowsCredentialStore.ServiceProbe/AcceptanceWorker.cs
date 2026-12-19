using System.Security.Principal;
using System.Text;
using System.Security.Cryptography;
using DirectPrintCloud.WindowsCredentialStore;

internal sealed class AcceptanceWorker(
    AcceptanceOptions options,
    IHostApplicationLifetime applicationLifetime,
    ILogger<AcceptanceWorker> logger) : BackgroundService
{
    private const string CredentialFileName = "credential.bin";
    private const string LocalServiceSid = "S-1-5-19";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            var actualSid = WindowsIdentity.GetCurrent().User?.Value;
            if (!string.Equals(actualSid, LocalServiceSid, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The acceptance service is not running as LocalService.");
            }

            var store = new WindowsCredentialFileStore(
                new WindowsCredentialFileStoreOptions(options.DataDirectory, CredentialFileName, LocalServiceSid));
            await using var session = await store.OpenSessionAsync(stoppingToken);
            await session.RecoverAtomicWriteAsync(CredentialFileName, stoppingToken);

            var expected = Encoding.UTF8.GetBytes("native-service-acceptance-" + Guid.NewGuid().ToString("N"));
            try
            {
                var existing = await session.ReadAsync(CredentialFileName, stoppingToken);
                if (existing is null)
                {
                    await session.CreateAsync(CredentialFileName, expected, stoppingToken);
                }
                else
                {
                    CryptographicOperations.ZeroMemory(existing);
                    await session.ReplaceAsync(CredentialFileName, expected, preserveBackup: false, stoppingToken);
                }

                var restored = await session.ReadAsync(CredentialFileName, stoppingToken);
                if (restored is null || !CryptographicOperations.FixedTimeEquals(expected, restored))
                {
                    throw new InvalidDataException("The protected credential did not round-trip.");
                }

                CryptographicOperations.ZeroMemory(restored);
                session.VerifyFileSecurity(CredentialFileName);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(expected);
            }

            await File.WriteAllTextAsync(options.ResultPath, "PASS:" + actualSid, stoppingToken);
            logger.LogInformation("Windows credential persistence passed under the configured service identity.");
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Windows credential persistence acceptance failed.");
            await File.WriteAllTextAsync(options.ResultPath, "FAIL:" + exception.GetType().Name, CancellationToken.None);
        }
        finally
        {
            applicationLifetime.StopApplication();
        }
    }
}
