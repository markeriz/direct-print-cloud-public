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

        app.MapGet("/health/ready", () => Results.Json(new
        {
            status = HealthStatus.Unhealthy.ToString(),
            reason = "Backend dependencies are not configured in this phase."
        }, statusCode: StatusCodes.Status503ServiceUnavailable));

        app.MapGet("/health", () => Results.Json(new
        {
            status = HealthStatus.Unhealthy.ToString(),
            reason = "Backend readiness is pending database and storage configuration."
        }, statusCode: StatusCodes.Status503ServiceUnavailable));
    }
}
