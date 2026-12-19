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
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var ambiguous = await db.PrintJobs.FromSqlInterpolated($"""
            SELECT * FROM print_jobs
            WHERE "Status" IN ({(int)PrintJobStatus.Submitting}, {(int)PrintJobStatus.SubmittedToSpooler})
              AND "LeaseExpiresAtUtc" IS NOT NULL
              AND "LeaseExpiresAtUtc" <= {now}
            FOR UPDATE SKIP LOCKED
            LIMIT 100
            """).ToListAsync(cancellationToken);
        foreach (var job in ambiguous)
        {
            var previous = job.Status;
            if (!job.MarkAmbiguousSubmissionUnknown(now)) continue;
            db.PrintJobEvents.Add(new DirectPrintCloud.Domain.Entities.PrintJobEvent(
                Guid.NewGuid(), job.Id, previous, PrintJobStatus.Unknown, "SubmissionAmbiguityRecovered", "Background", null,
                Guid.NewGuid().ToString("N"), null));
        }

        var safeAbandoned = await db.PrintJobs.FromSqlInterpolated($"""
            SELECT * FROM print_jobs
            WHERE "Status" IN ({(int)PrintJobStatus.Claimed}, {(int)PrintJobStatus.Downloading}, {(int)PrintJobStatus.Prepared})
              AND "LeaseExpiresAtUtc" IS NOT NULL
              AND "LeaseExpiresAtUtc" <= {now}
            FOR UPDATE SKIP LOCKED
            LIMIT 100
            """).ToListAsync(cancellationToken);
        foreach (var job in safeAbandoned)
        {
            var previous = job.Status;
            if (!job.RequeueAfterSafeLeaseExpiry(now)) continue;
            db.PrintJobEvents.Add(new DirectPrintCloud.Domain.Entities.PrintJobEvent(
                Guid.NewGuid(), job.Id, previous, PrintJobStatus.Queued, "LeaseExpired", "Background", null,
                Guid.NewGuid().ToString("N"), null));
        }

        var expiredJobs = await db.PrintJobs.FromSqlInterpolated($"""
            SELECT * FROM print_jobs
            WHERE "Status" IN ({(int)PrintJobStatus.Queued}, {(int)PrintJobStatus.Failed})
              AND "ExpiresAtUtc" <= {now}
            FOR UPDATE SKIP LOCKED
            LIMIT 100
            """).ToListAsync(cancellationToken);
        foreach (var job in expiredJobs)
        {
            var previous = job.Status;
            if (!job.TransitionTo(PrintJobStatus.Expired, now)) continue;
            db.PrintJobEvents.Add(new DirectPrintCloud.Domain.Entities.PrintJobEvent(
                Guid.NewGuid(), job.Id, previous, PrintJobStatus.Expired, "JobExpired", "Background", null,
                Guid.NewGuid().ToString("N"), null));
        }

        var refreshTokens = await db.RefreshTokens.Where(x => x.ExpiresAtUtc <= now).Take(500).ToListAsync(cancellationToken);
        db.RefreshTokens.RemoveRange(refreshTokens);

        var enrollmentCodes = await db.EnrollmentCodes.Where(x => x.ExpiresAtUtc <= now || x.UsedAtUtc != null).Take(500).ToListAsync(cancellationToken);
        db.EnrollmentCodes.RemoveRange(enrollmentCodes);

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
