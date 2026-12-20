using Microsoft.Extensions.Hosting.WindowsServices;

var builder = Host.CreateApplicationBuilder();
switch (args)
{
    case ["native", var serviceName, var dataDirectory, var resultPath, var serviceReadyPath, var temporaryReadyPath, var temporaryReleasePath]:
        builder.Services.AddWindowsService(options => options.ServiceName = serviceName);
        builder.Services.AddSingleton(new AcceptanceOptions(
            dataDirectory,
            resultPath,
            serviceReadyPath,
            temporaryReadyPath,
            temporaryReleasePath));
        builder.Services.AddHostedService<AcceptanceWorker>();
        break;

    case ["deny-read", var serviceName, var credentialPath, var resultPath]:
        builder.Services.AddWindowsService(options => options.ServiceName = serviceName);
        builder.Services.AddSingleton(new UnauthorizedAccessOptions(credentialPath, resultPath));
        builder.Services.AddHostedService<UnauthorizedAccessWorker>();
        break;

    default:
        throw new ArgumentException("The service probe received an unsupported acceptance mode.");
}

builder.Logging.ClearProviders();
await builder.Build().RunAsync();

internal sealed record AcceptanceOptions(
    string DataDirectory,
    string ResultPath,
    string ServiceReadyPath,
    string TemporaryReadyPath,
    string TemporaryReleasePath);

internal sealed record UnauthorizedAccessOptions(string CredentialPath, string ResultPath);
