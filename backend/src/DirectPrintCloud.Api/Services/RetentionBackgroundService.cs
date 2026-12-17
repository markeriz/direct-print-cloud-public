using DirectPrintCloud.Domain.Enums;
using DirectPrintCloud.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DirectPrintCloud.Api.Services;

public sealed class RetentionBackgroundService(IServiceScopeFactory scopeFactory, ILogger<RetentionBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Retention batch failed.");
            }

            try
            {
                await Task.Delay(TimeSpan.FromMinutes(15), stoppingToken);
            }
            catch (OperationCanceledException) { }
        }
    }

    private async Task RunOnceAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DirectPrintCloudDbContext>();
        var now = DateTimeOffset.UtcNow;

        var expiredJobs = await db.PrintJobs.Where(x =>
            x.Status != PrintJobStatus.SpoolerCompleted &&
            x.Status != PrintJobStatus.Failed &&
            x.Status != PrintJobStatus.Cancelled &&
            x.Status != PrintJobStatus.Expired &&
            x.ExpiresAtUtc <= now).Take(100).ToListAsync(cancellationToken);
        foreach (var job in expiredJobs)
        {
            var previous = job.Status;
            job.TransitionTo(PrintJobStatus.Expired, now);
            db.PrintJobEvents.Add(new DirectPrintCloud.Domain.Entities.PrintJobEvent(
                Guid.NewGuid(), job.Id, previous, PrintJobStatus.Expired, "JobExpired", "Background", null,
                Guid.NewGuid().ToString("N"), null));
        }

        var abandoned = await db.PrintJobs.Where(x =>
            x.Status == PrintJobStatus.Claimed &&
            x.LeaseExpiresAtUtc != null &&
            x.LeaseExpiresAtUtc <= now).Take(100).ToListAsync(cancellationToken);
        foreach (var job in abandoned)
        {
            var previous = job.Status;
            job.TransitionTo(PrintJobStatus.Queued, now);
            db.PrintJobEvents.Add(new DirectPrintCloud.Domain.Entities.PrintJobEvent(
                Guid.NewGuid(), job.Id, previous, PrintJobStatus.Queued, "LeaseExpired", "Background", null,
                Guid.NewGuid().ToString("N"), null));
        }

        var refreshTokens = await db.RefreshTokens.Where(x => x.ExpiresAtUtc <= now).Take(500).ToListAsync(cancellationToken);
        db.RefreshTokens.RemoveRange(refreshTokens);

        var enrollmentCodes = await db.EnrollmentCodes.Where(x => x.ExpiresAtUtc <= now || x.UsedAtUtc != null).Take(500).ToListAsync(cancellationToken);
        db.EnrollmentCodes.RemoveRange(enrollmentCodes);

        await db.SaveChangesAsync(cancellationToken);
    }
}
