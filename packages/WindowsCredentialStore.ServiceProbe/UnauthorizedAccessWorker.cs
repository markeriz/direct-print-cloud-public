using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;

internal sealed class UnauthorizedAccessWorker(
    UnauthorizedAccessOptions options,
    IHostApplicationLifetime applicationLifetime) : BackgroundService
{
    private const string NetworkServiceSid = "S-1-5-20";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var actualSid = WindowsIdentity.GetCurrent().User?.Value;
        try
        {
            if (!string.Equals(actualSid, NetworkServiceSid, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The access-denial probe is not running as NetworkService.");
            }

            byte[]? value = null;
            try
            {
                value = await File.ReadAllBytesAsync(options.CredentialPath, stoppingToken);
            }
            catch (UnauthorizedAccessException)
            {
                await WriteResultAsync(new
                {
                    status = "PASS",
                    actualSid,
                    accessResult = "Denied"
                }, stoppingToken);
                return;
            }
            finally
            {
                if (value is not null)
                {
                    CryptographicOperations.ZeroMemory(value);
                }
            }

            await WriteResultAsync(new
            {
                status = "FAIL",
                actualSid,
                accessResult = "UnexpectedlyReadable"
            }, stoppingToken);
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
            applicationLifetime.StopApplication();
        }
    }

    private async Task WriteResultAsync(object result, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(result, new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        });
        await File.WriteAllTextAsync(options.ResultPath, json, cancellationToken);
    }
}
