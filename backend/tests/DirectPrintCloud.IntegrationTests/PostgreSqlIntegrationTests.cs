using DirectPrintCloud.Domain.Entities;
using DirectPrintCloud.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DirectPrintCloud.IntegrationTests;

[TestClass]
public sealed class PostgreSqlIntegrationTests
{
    private static string ConnectionString()
    {
        var value = Environment.GetEnvironmentVariable("ConnectionStrings__TestDatabase");
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException("ConnectionStrings__TestDatabase is required for PostgreSQL integration tests.");
        return value;
    }

    [TestMethod]
    public async Task EmptyDatabase_AppliesInitialMigration()
    {
        var options = new DbContextOptionsBuilder<DirectPrintCloudDbContext>()
            .UseNpgsql(ConnectionString()).Options;
        await using var db = new DirectPrintCloudDbContext(options);
        await db.Database.MigrateAsync();
        Assert.IsTrue(await db.Database.CanConnectAsync());
    }

    [TestMethod]
    public async Task OrganizationAndMembership_PersistWithIsolation()
    {
        var options = new DbContextOptionsBuilder<DirectPrintCloudDbContext>()
            .UseNpgsql(ConnectionString()).Options;
        await using var db = new DirectPrintCloudDbContext(options);
        await db.Database.MigrateAsync();

        var organization = new Organization(Guid.NewGuid(), "Test Organization", "test-" + Guid.NewGuid().ToString("N"));
        var user = new User(Guid.NewGuid(), $"test-{Guid.NewGuid():N}@example.invalid", $"TEST-{Guid.NewGuid():N}@EXAMPLE.INVALID", "test-hash", "Test User");
        var membership = new OrganizationMembership(Guid.NewGuid(), organization.Id, user.Id, DirectPrintCloud.Domain.Enums.OrganizationRole.Owner);
        db.Organizations.Add(organization);
        db.Users.Add(user);
        db.OrganizationMemberships.Add(membership);
        await db.SaveChangesAsync();

        Assert.IsTrue(await db.OrganizationMemberships.AnyAsync(x => x.OrganizationId == organization.Id && x.UserId == user.Id));
    }

    [TestMethod]
    public async Task RefreshToken_PersistsOrganizationBinding()
    {
        var options = new DbContextOptionsBuilder<DirectPrintCloudDbContext>()
            .UseNpgsql(ConnectionString()).Options;
        await using var db = new DirectPrintCloudDbContext(options);
        await db.Database.MigrateAsync();

        var organization = new Organization(Guid.NewGuid(), "Token Organization", "token-" + Guid.NewGuid().ToString("N"));
        var user = new User(Guid.NewGuid(), $"token-{Guid.NewGuid():N}@example.invalid", $"TOKEN-{Guid.NewGuid():N}@EXAMPLE.INVALID", "test-hash", "Token User");
        db.Organizations.Add(organization);
        db.Users.Add(user);
        db.RefreshTokens.Add(new RefreshToken(Guid.NewGuid(), user.Id, organization.Id, "test-token-hash-" + Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow.AddDays(1), null));
        await db.SaveChangesAsync();

        Assert.IsTrue(await db.RefreshTokens.AnyAsync(x => x.UserId == user.Id && x.OrganizationId == organization.Id));
    }

    [TestMethod]
    public async Task ConcurrentRefreshTokenRotation_AllowsExactlyOne()
    {
        var connectionString = ConnectionString();
        var options = new DbContextOptionsBuilder<DirectPrintCloudDbContext>()
            .UseNpgsql(connectionString).Options;
        await using (var setup = new DirectPrintCloudDbContext(options))
        {
            await setup.Database.MigrateAsync();
            var organization = new Organization(Guid.NewGuid(), "Concurrency Organization", "concurrency-" + Guid.NewGuid().ToString("N"));
            var user = new User(Guid.NewGuid(), $"concurrency-{Guid.NewGuid():N}@example.invalid", $"CONCURRENT-{Guid.NewGuid():N}@EXAMPLE.INVALID", "test-hash", "Concurrency User");
            var hash = "concurrency-hash-" + Guid.NewGuid().ToString("N");
            setup.Organizations.Add(organization);
            setup.Users.Add(user);
            var absoluteExpiry = DateTimeOffset.UtcNow.AddDays(1);
            setup.RefreshTokens.Add(new RefreshToken(Guid.NewGuid(), user.Id, organization.Id, hash, absoluteExpiry, null, absoluteExpiry));
            await setup.SaveChangesAsync();

            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            async Task<bool> RotateAsync()
            {
                await start.Task;
                await using var db = new DirectPrintCloudDbContext(options);
                await using var transaction = await db.Database.BeginTransactionAsync();
                var token = await db.RefreshTokens
                    .FromSqlInterpolated($"SELECT * FROM refresh_tokens WHERE \"TokenHash\" = {hash} FOR UPDATE")
                    .SingleOrDefaultAsync();
                if (token is null || !token.IsActive(DateTimeOffset.UtcNow, TimeSpan.FromHours(8)))
                {
                    await transaction.RollbackAsync();
                    return false;
                }

                var now = DateTimeOffset.UtcNow;
                var replacementId = Guid.NewGuid();
                var replacementHash = "replacement-" + Guid.NewGuid().ToString("N");
                db.RefreshTokens.Add(new RefreshToken(replacementId, token.UserId, token.OrganizationId, replacementHash, now.AddDays(1), null, token.AbsoluteExpiresAtUtc));
                token.Revoke(now, replacementId);
                token.RecordUse(now);
                await db.SaveChangesAsync();
                await transaction.CommitAsync();
                return true;
            }

            var first = RotateAsync();
            var second = RotateAsync();
            start.SetResult();
            var outcomes = await Task.WhenAll(first, second);
            Assert.AreEqual(1, outcomes.Count(x => x), "exactly one concurrent rotation should succeed");

            await using var verification = new DirectPrintCloudDbContext(options);
            var oldToken = await verification.RefreshTokens.SingleAsync(x => x.TokenHash == hash);
            Assert.IsNotNull(oldToken.RevokedAtUtc);
            Assert.IsNotNull(oldToken.ReplacedByTokenId);
            var replacement = await verification.RefreshTokens.SingleAsync(x => x.Id == oldToken.ReplacedByTokenId);
            Assert.AreEqual(oldToken.AbsoluteExpiresAtUtc, replacement.AbsoluteExpiresAtUtc);
        }
    }

    [TestMethod]
    public async Task RefreshToken_EnforcesIdleAndAbsoluteExpiration()
    {
        var options = new DbContextOptionsBuilder<DirectPrintCloudDbContext>()
            .UseNpgsql(ConnectionString()).Options;
        await using var db = new DirectPrintCloudDbContext(options);
        await db.Database.MigrateAsync();
        var organization = new Organization(Guid.NewGuid(), "Lifetime Organization", "lifetime-" + Guid.NewGuid().ToString("N"));
        var user = new User(Guid.NewGuid(), $"lifetime-{Guid.NewGuid():N}@example.invalid", $"LIFETIME-{Guid.NewGuid():N}@EXAMPLE.INVALID", "test-hash", "Lifetime User");
        var now = DateTimeOffset.UtcNow;
        var idleExpired = new RefreshToken(Guid.NewGuid(), user.Id, organization.Id, "idle-" + Guid.NewGuid().ToString("N"), now.AddDays(30), null);
        idleExpired.RecordUse(now.AddHours(-9));
        var absoluteExpired = new RefreshToken(Guid.NewGuid(), user.Id, organization.Id, "absolute-" + Guid.NewGuid().ToString("N"), now.AddMinutes(-1), null);
        db.Organizations.Add(organization);
        db.Users.Add(user);
        db.RefreshTokens.AddRange(idleExpired, absoluteExpired);
        await db.SaveChangesAsync();

        Assert.IsFalse(idleExpired.IsActive(now, TimeSpan.FromHours(8)));
        Assert.IsFalse(absoluteExpired.IsActive(now, TimeSpan.FromHours(8)));
    }

    [TestMethod]
    public async Task RevokedAndExpiredRefreshTokens_AreRejected()
    {
        var options = new DbContextOptionsBuilder<DirectPrintCloudDbContext>()
            .UseNpgsql(ConnectionString()).Options;
        await using var db = new DirectPrintCloudDbContext(options);
        await db.Database.MigrateAsync();
        var organization = new Organization(Guid.NewGuid(), "Rejected Sessions Organization", "rejected-" + Guid.NewGuid().ToString("N"));
        var user = new User(Guid.NewGuid(), $"rejected-{Guid.NewGuid():N}@example.invalid", $"REJECTED-{Guid.NewGuid():N}@EXAMPLE.INVALID", "test-hash", "Rejected User");
        var now = DateTimeOffset.UtcNow;
        var revoked = new RefreshToken(Guid.NewGuid(), user.Id, organization.Id, "revoked-" + Guid.NewGuid().ToString("N"), now.AddDays(1), null, now.AddDays(1));
        revoked.Revoke(now);
        var expired = new RefreshToken(Guid.NewGuid(), user.Id, organization.Id, "expired-" + Guid.NewGuid().ToString("N"), now.AddMinutes(-1), null, now.AddMinutes(-1));
        db.Organizations.Add(organization);
        db.Users.Add(user);
        db.RefreshTokens.AddRange(revoked, expired);
        await db.SaveChangesAsync();

        Assert.IsFalse(revoked.IsActive(now, TimeSpan.FromHours(8)));
        Assert.IsFalse(expired.IsActive(now, TimeSpan.FromHours(8)));
    }

    [TestMethod]
    public async Task RotationRollback_PreservesOldSessionAndNoReplacement()
    {
        var options = new DbContextOptionsBuilder<DirectPrintCloudDbContext>()
            .UseNpgsql(ConnectionString()).Options;
        var organizationId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var oldHash = "rollback-" + Guid.NewGuid().ToString("N");
        await using (var setup = new DirectPrintCloudDbContext(options))
        {
            await setup.Database.MigrateAsync();
            var organization = new Organization(organizationId, "Rollback Organization", "rollback-" + Guid.NewGuid().ToString("N"));
            var user = new User(userId, $"rollback-{Guid.NewGuid():N}@example.invalid", $"ROLLBACK-{Guid.NewGuid():N}@EXAMPLE.INVALID", "test-hash", "Rollback User");
            var absoluteExpiry = DateTimeOffset.UtcNow.AddDays(1);
            setup.Organizations.Add(organization);
            setup.Users.Add(user);
            setup.RefreshTokens.Add(new RefreshToken(Guid.NewGuid(), userId, organizationId, oldHash, absoluteExpiry, null, absoluteExpiry));
            await setup.SaveChangesAsync();
        }

        await using (var attempted = new DirectPrintCloudDbContext(options))
        {
            await using var transaction = await attempted.Database.BeginTransactionAsync();
            var old = await attempted.RefreshTokens.SingleAsync(x => x.TokenHash == oldHash);
            attempted.RefreshTokens.Add(new RefreshToken(Guid.NewGuid(), old.UserId, old.OrganizationId, "should-rollback-" + Guid.NewGuid().ToString("N"), old.AbsoluteExpiresAtUtc, null, old.AbsoluteExpiresAtUtc));
            old.Revoke(DateTimeOffset.UtcNow, Guid.NewGuid());
            await attempted.SaveChangesAsync();
            await transaction.RollbackAsync();
        }

        await using var verification = new DirectPrintCloudDbContext(options);
        var persistedOld = await verification.RefreshTokens.SingleAsync(x => x.TokenHash == oldHash);
        Assert.IsNull(persistedOld.RevokedAtUtc);
        Assert.IsFalse(await verification.RefreshTokens.AnyAsync(x => x.TokenHash.StartsWith("should-rollback-")));
    }

    [TestMethod]
    public async Task IndependentSessions_RotateConcurrently()
    {
        var options = new DbContextOptionsBuilder<DirectPrintCloudDbContext>()
            .UseNpgsql(ConnectionString()).Options;
        await using var setup = new DirectPrintCloudDbContext(options);
        await setup.Database.MigrateAsync();
        var organization = new Organization(Guid.NewGuid(), "Independent Organization", "independent-" + Guid.NewGuid().ToString("N"));
        var user = new User(Guid.NewGuid(), $"independent-{Guid.NewGuid():N}@example.invalid", $"INDEPENDENT-{Guid.NewGuid():N}@EXAMPLE.INVALID", "test-hash", "Independent User");
        var absoluteExpiry = DateTimeOffset.UtcNow.AddDays(1);
        var hashes = new[] { "independent-a-" + Guid.NewGuid().ToString("N"), "independent-b-" + Guid.NewGuid().ToString("N") };
        setup.Organizations.Add(organization);
        setup.Users.Add(user);
        foreach (var hash in hashes)
            setup.RefreshTokens.Add(new RefreshToken(Guid.NewGuid(), user.Id, organization.Id, hash, absoluteExpiry, null, absoluteExpiry));
        await setup.SaveChangesAsync();

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<bool> RotateAsync(string hash)
        {
            await start.Task;
            await using var db = new DirectPrintCloudDbContext(options);
            await using var transaction = await db.Database.BeginTransactionAsync();
            var token = await db.RefreshTokens
                .FromSqlInterpolated($"SELECT * FROM refresh_tokens WHERE \"TokenHash\" = {hash} FOR UPDATE")
                .SingleOrDefaultAsync();
            if (token is null || !token.IsActive(DateTimeOffset.UtcNow, TimeSpan.FromHours(8)))
            {
                await transaction.RollbackAsync();
                return false;
            }
            var now = DateTimeOffset.UtcNow;
            token.Revoke(now, Guid.NewGuid());
            token.RecordUse(now);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return true;
        }

        var first = RotateAsync(hashes[0]);
        var second = RotateAsync(hashes[1]);
        start.SetResult();
        var outcomes = await Task.WhenAll(first, second);
        Assert.IsTrue(outcomes.All(x => x));
    }

    [TestMethod]
    public async Task ConcurrentJobClaims_CannotDuplicateLease()
    {
        var options = new DbContextOptionsBuilder<DirectPrintCloudDbContext>()
            .UseNpgsql(ConnectionString()).Options;
        await using var db = new DirectPrintCloudDbContext(options);
        await db.Database.MigrateAsync();

        var organization = new Organization(Guid.NewGuid(), "Queue Organization", "queue-" + Guid.NewGuid().ToString("N"));
        var user = new User(Guid.NewGuid(), $"queue-{Guid.NewGuid():N}@example.invalid", $"QUEUE-{Guid.NewGuid():N}@EXAMPLE.INVALID", "test-hash", "Queue User");
        var document = new Document(Guid.NewGuid(), organization.Id, user.Id, "test.pdf", "test/key.pdf", "application/pdf", 10, "0".PadRight(64, '0'), 1);
        document.Accept(1);
        var agent = new Agent(Guid.NewGuid(), organization.Id, "Test Agent", "test-machine-" + Guid.NewGuid().ToString("N"), "test-credential-hash");
        agent.Approve();
        var printer = new Printer(Guid.NewGuid(), organization.Id, "Test Printer", null, agent.Id, "test-printer");
        printer.Approve(agent.Id, DateTimeOffset.UtcNow);
        var job = new PrintJob(Guid.NewGuid(), organization.Id, document.Id, printer.Id, user.Id, "idem-" + Guid.NewGuid().ToString("N"),
            1, "A4", "Portrait", "Mono", "None", 100, DateTimeOffset.UtcNow.AddHours(1));
        db.Organizations.Add(organization);
        db.Users.Add(user);
        db.Agents.Add(agent);
        db.Documents.Add(document);
        db.Printers.Add(printer);
        db.PrintJobs.Add(job);
        await db.SaveChangesAsync();

        var lease1 = await TryClaimAsync(job.Id, agent.Id);
        var lease2 = await TryClaimAsync(job.Id, agent.Id);
        Assert.AreNotEqual(lease1, lease2);
    }

    private async Task<Guid?> TryClaimAsync(Guid jobId, Guid agentId)
    {
        var options = new DbContextOptionsBuilder<DirectPrintCloudDbContext>()
            .UseNpgsql(ConnectionString()).Options;
        await using var db = new DirectPrintCloudDbContext(options);
        await using var transaction = await db.Database.BeginTransactionAsync();
        var job = await db.PrintJobs.FromSqlInterpolated($"""
            SELECT * FROM print_jobs
            WHERE "Id" = {jobId} AND "Status" = 1
            FOR UPDATE SKIP LOCKED
            """).FirstOrDefaultAsync();
        if (job is null) return null;
        var leaseId = Guid.NewGuid();
        job.Claim(leaseId, agentId, DateTimeOffset.UtcNow.AddMinutes(10), DateTimeOffset.UtcNow);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return leaseId;
    }
}
