using Microsoft.Extensions.Hosting.WindowsServices;

if (args.Length != 2)
{
    throw new ArgumentException("The service probe requires a data directory and result path.");
}

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddWindowsService(options => options.ServiceName = "DPC Credential Store Acceptance");
builder.Services.AddSingleton(new AcceptanceOptions(args[0], args[1]));
builder.Services.AddHostedService<AcceptanceWorker>();
await builder.Build().RunAsync();

internal sealed record AcceptanceOptions(string DataDirectory, string ResultPath);
