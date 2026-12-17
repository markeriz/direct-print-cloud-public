using Microsoft.Extensions.Diagnostics.HealthChecks;

public static class HealthEndpoints
{
    public static void MapHealthEndpoints(this WebApplication app)
    {
        app.MapGet("/health/live", () => Results.Ok(new
        {
            status = HealthStatus.Healthy.ToString(),
            service = "DirectPrintCloud.Api"
        }));
        app.MapGet("/health/ready", async (IServiceProvider services, CancellationToken cancellationToken) =>
        {
            try
            {
                var db = services.GetRequiredService<DirectPrintCloud.Infrastructure.Persistence.DirectPrintCloudDbContext>();
                if (!await db.Database.CanConnectAsync(cancellationToken))
                {
                    return Results.Json(new { status = HealthStatus.Unhealthy.ToString(), reason = "Database unavailable." }, statusCode: StatusCodes.Status503ServiceUnavailable);
                }
                return Results.Json(new { status = HealthStatus.Healthy.ToString(), service = "DirectPrintCloud.Api" });
            }
            catch
            {
                return Results.Json(new { status = HealthStatus.Unhealthy.ToString(), reason = "Database unavailable." }, statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        });
        app.MapGet("/health", async (IServiceProvider services, CancellationToken cancellationToken) =>
        {
            try
            {
                var db = services.GetRequiredService<DirectPrintCloud.Infrastructure.Persistence.DirectPrintCloudDbContext>();
                if (!await db.Database.CanConnectAsync(cancellationToken))
                    return Results.Json(new { status = HealthStatus.Unhealthy.ToString(), reason = "Database unavailable." }, statusCode: StatusCodes.Status503ServiceUnavailable);
                return Results.Json(new { status = HealthStatus.Healthy.ToString(), service = "DirectPrintCloud.Api" });
            }
            catch
            {
                return Results.Json(new { status = HealthStatus.Unhealthy.ToString(), reason = "Database unavailable." }, statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        });
    }
}
