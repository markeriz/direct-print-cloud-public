using DirectPrintCloud.Domain.Entities;
using DirectPrintCloud.Domain.Enums;
using DirectPrintCloud.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using DirectPrintCloud.Api.Security;
using Npgsql;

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
    public async Task Stage731Migration_UpgradesAndRollsBackIsolatedDatabase()
    {
        var sourceConnection = new NpgsqlConnectionStringBuilder(ConnectionString());
        var databaseName = $"stage731_migration_{Guid.NewGuid():N}";
        var adminConnection = new NpgsqlConnectionStringBuilder(sourceConnection.ConnectionString)
        {
            Database = "postgres"
        };

        await using (var connection = new NpgsqlConnection(adminConnection.ConnectionString))
        {
            await connection.OpenAsync();
            await using var createDatabase = new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", connection);
            await createDatabase.ExecuteNonQueryAsync();
        }

        try
        {
            sourceConnection.Database = databaseName;
            var options = new DbContextOptionsBuilder<DirectPrintCloudDbContext>()
                .UseNpgsql(sourceConnection.ConnectionString).Options;
            await using var db = new DirectPrintCloudDbContext(options);

            const string predecessorMigration = "20261219000000_Stage71ContractHardening";
            await db.Database.MigrateAsync(predecessorMigration);
            CollectionAssert.Contains(
                (await db.Database.GetAppliedMigrationsAsync()).ToArray(),
                predecessorMigration);
            CollectionAssert.DoesNotContain(
                (await db.Database.GetAppliedMigrationsAsync()).ToArray(),
                "20261219010000_Stage731AgentContracts");

            await db.Database.MigrateAsync();
            CollectionAssert.Contains(
                (await db.Database.GetAppliedMigrationsAsync()).ToArray(),
                "20261219010000_Stage731AgentContracts");
            Assert.IsTrue(await db.Database.SqlQueryRaw<bool>("""
                SELECT EXISTS (
                    SELECT 1 FROM information_schema.columns
                    WHERE table_schema = 'public'
                      AND table_name = 'print_jobs'
                      AND column_name = 'ActiveAttemptId'
                ) AS "Value"
                """).SingleAsync());

            await db.Database.MigrateAsync(predecessorMigration);
            CollectionAssert.DoesNotContain(
                (await db.Database.GetAppliedMigrationsAsync()).ToArray(),
                "20261219010000_Stage731AgentContracts");
            Assert.IsFalse(await db.Database.SqlQueryRaw<bool>("""
                SELECT EXISTS (
                    SELECT 1 FROM information_schema.columns
                    WHERE table_schema = 'public'
                      AND table_name = 'print_jobs'
                      AND column_name = 'ActiveAttemptId'
                ) AS "Value"
                """).SingleAsync());

            await db.Database.MigrateAsync();
            CollectionAssert.Contains(
                (await db.Database.GetAppliedMigrationsAsync()).ToArray(),
                "20261219010000_Stage731AgentContracts");
        }
        finally
        {
            using (var pooledConnection = new NpgsqlConnection(sourceConnection.ConnectionString))
                NpgsqlConnection.ClearPool(pooledConnection);

            await using var connection = new NpgsqlConnection(adminConnection.ConnectionString);
            await connection.OpenAsync();
            await using var dropDatabase = new NpgsqlCommand($"DROP DATABASE \"{databaseName}\"", connection);
            await dropDatabase.ExecuteNonQueryAsync();
        }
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

        var claims = await Task.WhenAll(
            TryClaimAsync(job.Id, agent.Id),
            TryClaimAsync(job.Id, agent.Id));
        Assert.AreEqual(1, claims.Count(claim => claim is not null));
        var acceptedClaim = claims.Single(claim => claim is not null)!;
        Assert.AreNotEqual(Guid.Empty, acceptedClaim.LeaseId);
        Assert.AreNotEqual(Guid.Empty, acceptedClaim.AttemptId);
        await using var verifyDb = new DirectPrintCloudDbContext(options);
        Assert.AreEqual(acceptedClaim.AttemptId, (await verifyDb.PrintJobs.SingleAsync(x => x.Id == job.Id)).ActiveAttemptId);
    }

    [TestMethod]
    public async Task PrintJobEvent_CorrelationIsUniqueAtDatabaseLevel()
    {
        var options = new DbContextOptionsBuilder<DirectPrintCloudDbContext>()
            .UseNpgsql(ConnectionString()).Options;
        await using var db = new DirectPrintCloudDbContext(options);
        await db.Database.MigrateAsync();

        var organization = new Organization(Guid.NewGuid(), "Event Organization", "event-" + Guid.NewGuid().ToString("N"));
        var user = new User(Guid.NewGuid(), $"event-{Guid.NewGuid():N}@example.invalid", $"EVENT-{Guid.NewGuid():N}@EXAMPLE.INVALID", "test-hash", "Event User");
        var document = new Document(Guid.NewGuid(), organization.Id, user.Id, "event.pdf", "event/key.pdf", "application/pdf", 10, "0".PadRight(64, '0'), 1);
        document.Accept(1);
        var agent = new Agent(Guid.NewGuid(), organization.Id, "Event Agent", "event-machine-" + Guid.NewGuid().ToString("N"), "event-credential");
        agent.Approve();
        var printer = new Printer(Guid.NewGuid(), organization.Id, "Event Printer", null, agent.Id, "event-printer");
        printer.Approve(agent.Id, DateTimeOffset.UtcNow);
        var job = new PrintJob(Guid.NewGuid(), organization.Id, document.Id, printer.Id, user.Id, "event-idem-" + Guid.NewGuid().ToString("N"),
            1, "A4", "Portrait", "Mono", "None", 50, DateTimeOffset.UtcNow.AddHours(1));
        db.Organizations.Add(organization);
        db.Users.Add(user);
        db.Agents.Add(agent);
        db.Printers.Add(printer);
        db.Documents.Add(document);
        db.PrintJobs.Add(job);
        await db.SaveChangesAsync();

        var correlationId = "duplicate-" + Guid.NewGuid().ToString("N");
        db.PrintJobEvents.Add(new PrintJobEvent(Guid.NewGuid(), job.Id, null, PrintJobStatus.Queued, "TestEvent", "Agent", agent.Id, correlationId, null));
        await db.SaveChangesAsync();

        var duplicateRejected = false;
        try
        {
            await using var duplicateDb = new DirectPrintCloudDbContext(options);
            duplicateDb.PrintJobEvents.Add(new PrintJobEvent(Guid.NewGuid(), job.Id, null, PrintJobStatus.Queued, "TestEvent", "Agent", agent.Id, correlationId, null));
            await duplicateDb.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            duplicateRejected = true;
        }
        Assert.IsTrue(duplicateRejected);
    }

    [TestMethod]
    public async Task Stage71Migration_DuplicateCorrelationsFailDiagnostic()
    {
        var options = new DbContextOptionsBuilder<DirectPrintCloudDbContext>()
            .UseNpgsql(ConnectionString()).Options;
        await using var db = new DirectPrintCloudDbContext(options);
        await db.Database.MigrateAsync();

        var organization = new Organization(Guid.NewGuid(), "Migration Org", "migration-" + Guid.NewGuid().ToString("N"));
        var user = new User(Guid.NewGuid(), $"migration-{Guid.NewGuid():N}@example.invalid", $"MIGRATION-{Guid.NewGuid():N}@EXAMPLE.INVALID", "test-hash", "Migration User");
        var document = new Document(Guid.NewGuid(), organization.Id, user.Id, "migration.pdf", "migration/key.pdf", "application/pdf", 10, "0".PadRight(64, '0'), 1);
        document.Accept(1);
        var agent = new Agent(Guid.NewGuid(), organization.Id, "Migration Agent", "migration-machine-" + Guid.NewGuid().ToString("N"), "migration-credential");
        agent.Approve();
        var printer = new Printer(Guid.NewGuid(), organization.Id, "Migration Printer", null, agent.Id, "migration-printer");
        printer.Approve(agent.Id, DateTimeOffset.UtcNow);
        var job = new PrintJob(Guid.NewGuid(), organization.Id, document.Id, printer.Id, user.Id, "migration-idem-" + Guid.NewGuid().ToString("N"),
            1, "A4", "Portrait", "Mono", "None", 50, DateTimeOffset.UtcNow.AddHours(1));
        db.Organizations.Add(organization);
        db.Users.Add(user);
        db.Agents.Add(agent);
        db.Printers.Add(printer);
        db.Documents.Add(document);
        db.PrintJobs.Add(job);
        await db.SaveChangesAsync();

        await db.Database.ExecuteSqlRawAsync("DROP INDEX IF EXISTS \"IX_print_job_events_job_correlation\"");
        var correlationId = "migration-duplicate-" + Guid.NewGuid().ToString("N");
        db.PrintJobEvents.Add(new PrintJobEvent(Guid.NewGuid(), job.Id, null, PrintJobStatus.Queued, "MigrationTest", "Agent", agent.Id, correlationId, null));
        db.PrintJobEvents.Add(new PrintJobEvent(Guid.NewGuid(), job.Id, null, PrintJobStatus.Queued, "MigrationTest", "Agent", agent.Id, correlationId, null));
        await db.SaveChangesAsync();

        var rejected = false;
        try
        {
            await db.Database.ExecuteSqlRawAsync("""
                DO $$
                BEGIN
                  IF EXISTS (
                    SELECT 1 FROM print_job_events
                    GROUP BY "PrintJobId", "CorrelationId"
                    HAVING COUNT(*) > 1
                  ) THEN
                    RAISE EXCEPTION 'Stage 7.1 migration cannot add event correlation uniqueness: duplicate PrintJobId/CorrelationId evidence exists.';
                  END IF;
                END $$;
                """);
        }
        catch (Npgsql.NpgsqlException)
        {
            rejected = true;
        }
        Assert.IsTrue(rejected);
    }

    [TestMethod]
    public async Task LeaseRecovery_RequeuesSafeStatesAndUnknownsAmbiguousStates()
    {
        var options = new DbContextOptionsBuilder<DirectPrintCloudDbContext>()
            .UseNpgsql(ConnectionString()).Options;
        await using var db = new DirectPrintCloudDbContext(options);
        await db.Database.MigrateAsync();

        var safeJob = new PrintJob(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            "safe-" + Guid.NewGuid().ToString("N"), 1, "A4", "Portrait", "Mono", "None", 50, DateTimeOffset.UtcNow.AddHours(1));
        safeJob.Claim(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(10), DateTimeOffset.UtcNow);
        Assert.IsTrue(safeJob.RequeueAfterSafeLeaseExpiry(DateTimeOffset.UtcNow.AddMinutes(11)));
        Assert.AreEqual(PrintJobStatus.Queued, safeJob.Status);
        Assert.IsNull(safeJob.LeaseId);

        var ambiguousJob = new PrintJob(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            "ambiguous-" + Guid.NewGuid().ToString("N"), 1, "A4", "Portrait", "Mono", "None", 50, DateTimeOffset.UtcNow.AddHours(1));
        var now = DateTimeOffset.UtcNow;
        ambiguousJob.Claim(Guid.NewGuid(), Guid.NewGuid(), now.AddMinutes(10), now);
        ambiguousJob.TransitionTo(PrintJobStatus.Downloading, now);
        ambiguousJob.TransitionTo(PrintJobStatus.Prepared, now);
        ambiguousJob.TransitionTo(PrintJobStatus.Submitting, now);
        Assert.IsTrue(ambiguousJob.MarkAmbiguousSubmissionUnknown(now.AddMinutes(11)));
        Assert.AreEqual(PrintJobStatus.Unknown, ambiguousJob.Status);
    }

    [TestMethod]
    public async Task ConcurrentDuplicateEvents_CreateOnlyOneHistoryEntry()
    {
        var options = new DbContextOptionsBuilder<DirectPrintCloudDbContext>()
            .UseNpgsql(ConnectionString()).Options;
        await using var db = new DirectPrintCloudDbContext(options);
        await db.Database.MigrateAsync();

        var organization = new Organization(Guid.NewGuid(), "Concurrent Event Org", "concurrent-event-" + Guid.NewGuid().ToString("N"));
        var user = new User(Guid.NewGuid(), $"ce-{Guid.NewGuid():N}@example.invalid", $"CE-{Guid.NewGuid():N}@EXAMPLE.INVALID", "test-hash", "Concurrent Event User");
        var document = new Document(Guid.NewGuid(), organization.Id, user.Id, "event.pdf", "event/key.pdf", "application/pdf", 10, "0".PadRight(64, '0'), 1);
        document.Accept(1);
        var agent = new Agent(Guid.NewGuid(), organization.Id, "Concurrent Event Agent", "ce-machine-" + Guid.NewGuid().ToString("N"), "ce-credential");
        agent.Approve();
        var printer = new Printer(Guid.NewGuid(), organization.Id, "Concurrent Event Printer", null, agent.Id, "ce-printer");
        printer.Approve(agent.Id, DateTimeOffset.UtcNow);
        var job = new PrintJob(Guid.NewGuid(), organization.Id, document.Id, printer.Id, user.Id, "ce-idem-" + Guid.NewGuid().ToString("N"),
            1, "A4", "Portrait", "Mono", "None", 50, DateTimeOffset.UtcNow.AddHours(1));
        db.Organizations.Add(organization);
        db.Users.Add(user);
        db.Agents.Add(agent);
        db.Printers.Add(printer);
        db.Documents.Add(document);
        db.PrintJobs.Add(job);
        await db.SaveChangesAsync();

        var correlationId = "concurrent-" + Guid.NewGuid().ToString("N");
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<bool> SubmitAsync()
        {
            await start.Task;
            try
            {
                await using var context = new DirectPrintCloudDbContext(options);
                await using var transaction = await context.Database.BeginTransactionAsync();
                var lockedJob = await context.PrintJobs.FromSqlInterpolated($"""
                    SELECT * FROM print_jobs WHERE "Id" = {job.Id} FOR UPDATE
                    """).FirstAsync();
                if (await context.PrintJobEvents.AnyAsync(x =>
                    x.PrintJobId == job.Id && x.CorrelationId == correlationId))
                    return false;
                context.PrintJobEvents.Add(new PrintJobEvent(Guid.NewGuid(), lockedJob.Id, null, lockedJob.Status,
                    "ConcurrentEvent", "Agent", agent.Id, correlationId, null));
                await context.SaveChangesAsync();
                await transaction.CommitAsync();
                return true;
            }
            catch (DbUpdateException)
            {
                return false;
            }
        }

        var first = SubmitAsync();
        var second = SubmitAsync();
        start.SetResult();
        var outcomes = await Task.WhenAll(first, second);

        Assert.AreEqual(1, outcomes.Count(x => x));
        await using var verifyDb = new DirectPrintCloudDbContext(options);
        Assert.AreEqual(1, await verifyDb.PrintJobEvents.CountAsync(x =>
            x.PrintJobId == job.Id && x.CorrelationId == correlationId));
    }

    [TestMethod]
    public async Task ConcurrentCancelAndSubmission_HaveDeterministicOutcome()
    {
        var options = new DbContextOptionsBuilder<DirectPrintCloudDbContext>()
            .UseNpgsql(ConnectionString()).Options;
        await using var db = new DirectPrintCloudDbContext(options);
        await db.Database.MigrateAsync();

        var organization = new Organization(Guid.NewGuid(), "Cancel Org", "cancel-" + Guid.NewGuid().ToString("N"));
        var user = new User(Guid.NewGuid(), $"cancel-{Guid.NewGuid():N}@example.invalid", $"CANCEL-{Guid.NewGuid():N}@EXAMPLE.INVALID", "test-hash", "Cancel User");
        var document = new Document(Guid.NewGuid(), organization.Id, user.Id, "cancel.pdf", "cancel/key.pdf", "application/pdf", 10, "0".PadRight(64, '0'), 1);
        document.Accept(1);
        var agent = new Agent(Guid.NewGuid(), organization.Id, "Cancel Agent", "cancel-machine-" + Guid.NewGuid().ToString("N"), "cancel-credential");
        agent.Approve();
        var printer = new Printer(Guid.NewGuid(), organization.Id, "Cancel Printer", null, agent.Id, "cancel-printer");
        printer.Approve(agent.Id, DateTimeOffset.UtcNow);
        var job = new PrintJob(Guid.NewGuid(), organization.Id, document.Id, printer.Id, user.Id, "cancel-idem-" + Guid.NewGuid().ToString("N"),
            1, "A4", "Portrait", "Mono", "None", 50, DateTimeOffset.UtcNow.AddHours(1));
        job.Claim(Guid.NewGuid(), agent.Id, DateTimeOffset.UtcNow.AddMinutes(10), DateTimeOffset.UtcNow);
        job.TransitionTo(PrintJobStatus.Downloading, DateTimeOffset.UtcNow);
        job.TransitionTo(PrintJobStatus.Prepared, DateTimeOffset.UtcNow);
        db.Organizations.Add(organization);
        db.Users.Add(user);
        db.Agents.Add(agent);
        db.Printers.Add(printer);
        db.Documents.Add(document);
        db.PrintJobs.Add(job);
        await db.SaveChangesAsync();

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<bool> CancelAsync()
        {
            await start.Task;
            await using var context = new DirectPrintCloudDbContext(options);
            await using var transaction = await context.Database.BeginTransactionAsync();
            var lockedJob = await context.PrintJobs.FromSqlInterpolated($"""
                SELECT * FROM print_jobs WHERE "Id" = {job.Id} FOR UPDATE
                """).FirstAsync();
            var success = lockedJob.Cancel(DateTimeOffset.UtcNow);
            if (success) await context.SaveChangesAsync();
            await transaction.CommitAsync();
            return success;
        }
        async Task<bool> SubmitAsync()
        {
            await start.Task;
            await using var context = new DirectPrintCloudDbContext(options);
            await using var transaction = await context.Database.BeginTransactionAsync();
            var lockedJob = await context.PrintJobs.FromSqlInterpolated($"""
                SELECT * FROM print_jobs WHERE "Id" = {job.Id} FOR UPDATE
                """).FirstAsync();
            var success = lockedJob.TransitionTo(PrintJobStatus.Submitting, DateTimeOffset.UtcNow);
            if (success) await context.SaveChangesAsync();
            await transaction.CommitAsync();
            return success;
        }

        var cancel = CancelAsync();
        var submit = SubmitAsync();
        start.SetResult();
        var outcomes = await Task.WhenAll(cancel, submit);
        Assert.AreEqual(1, outcomes.Count(x => x));

        await using var verifyDb = new DirectPrintCloudDbContext(options);
        var finalJob = await verifyDb.PrintJobs.SingleAsync(x => x.Id == job.Id);
        Assert.IsTrue(finalJob.Status is PrintJobStatus.Cancelled or PrintJobStatus.Submitting);
    }

    [TestMethod]
    public async Task ConcurrentEnrollmentRedemption_CreatesOnlyOneAgent()
    {
        var options = new DbContextOptionsBuilder<DirectPrintCloudDbContext>()
            .UseNpgsql(ConnectionString()).Options;
        await using var db = new DirectPrintCloudDbContext(options);
        await db.Database.MigrateAsync();

        var organization = new Organization(Guid.NewGuid(), "Enrollment Org", "enrollment-" + Guid.NewGuid().ToString("N"));
        var codeHash = CryptoHelper.Sha256Hex("concurrent-enrollment-" + Guid.NewGuid().ToString("N"));
        var enrollment = new EnrollmentCode(Guid.NewGuid(), organization.Id, codeHash, DateTimeOffset.UtcNow.AddMinutes(15));
        db.Organizations.Add(organization);
        db.EnrollmentCodes.Add(enrollment);
        await db.SaveChangesAsync();

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<bool> RedeemAsync(string machine)
        {
            await start.Task;
            try
            {
                await using var context = new DirectPrintCloudDbContext(options);
                await using var transaction = await context.Database.BeginTransactionAsync();
                var locked = await context.EnrollmentCodes
                    .FromSqlInterpolated($"""SELECT * FROM enrollment_codes WHERE "CodeHash" = {codeHash} FOR UPDATE""")
                    .FirstOrDefaultAsync();
                if (locked is null || !locked.IsUsable(DateTimeOffset.UtcNow))
                    return false;
                var agent = new Agent(Guid.NewGuid(), organization.Id, "Concurrent Agent", machine,
                    CryptoHelper.Sha256Hex(CryptoHelper.RandomToken()));
                locked.MarkUsed(DateTimeOffset.UtcNow);
                context.Agents.Add(agent);
                await context.SaveChangesAsync();
                await transaction.CommitAsync();
                return true;
            }
            catch (DbUpdateException)
            {
                return false;
            }
        }

        var first = RedeemAsync("machine-1");
        var second = RedeemAsync("machine-2");
        start.SetResult();
        var outcomes = await Task.WhenAll(first, second);

        Assert.AreEqual(1, outcomes.Count(x => x));
        await using var verifyDb = new DirectPrintCloudDbContext(options);
        Assert.AreEqual(1, await verifyDb.Agents.CountAsync(x => x.OrganizationId == organization.Id));
    }

    [TestMethod]
    public async Task ConcurrentCredentialRotation_LeavesOnlyOneValidCredential()
    {
        var options = new DbContextOptionsBuilder<DirectPrintCloudDbContext>()
            .UseNpgsql(ConnectionString()).Options;
        await using var db = new DirectPrintCloudDbContext(options);
        await db.Database.MigrateAsync();

        var organization = new Organization(Guid.NewGuid(), "Rotation Org", "rotation-" + Guid.NewGuid().ToString("N"));
        var agent = new Agent(Guid.NewGuid(), organization.Id, "Rotation Agent", "rotation-machine-" + Guid.NewGuid().ToString("N"),
            CryptoHelper.Sha256Hex("old-credential-" + Guid.NewGuid().ToString("N")));
        agent.Approve();
        db.Organizations.Add(organization);
        db.Agents.Add(agent);
        await db.SaveChangesAsync();

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<bool> RotateAsync()
        {
            await start.Task;
            await using var context = new DirectPrintCloudDbContext(options);
            await using var transaction = await context.Database.BeginTransactionAsync();
            var locked = await context.Agents
                .FromSqlInterpolated($"""SELECT * FROM agents WHERE "Id" = {agent.Id} FOR UPDATE""")
                .FirstAsync();
            var oldHash = locked.CredentialHash;
            locked.RotateCredential(CryptoHelper.Sha256Hex("new-" + Guid.NewGuid().ToString("N")), DateTimeOffset.UtcNow);
            await context.SaveChangesAsync();
            await transaction.CommitAsync();
            return !string.Equals(oldHash, locked.CredentialHash, StringComparison.Ordinal);
        }

        var first = RotateAsync();
        var second = RotateAsync();
        start.SetResult();
        var outcomes = await Task.WhenAll(first, second);
        Assert.AreEqual(2, outcomes.Count(x => x));

        await using var verifyDb = new DirectPrintCloudDbContext(options);
        var finalAgent = await verifyDb.Agents.SingleAsync(x => x.Id == agent.Id);
        Assert.AreEqual(3, finalAgent.CredentialVersion);
    }

    private async Task<ClaimIdentity?> TryClaimAsync(Guid jobId, Guid agentId)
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
        var attemptId = Guid.NewGuid();
        job.Claim(leaseId, attemptId, agentId, DateTimeOffset.UtcNow.AddMinutes(10), DateTimeOffset.UtcNow);
        await db.SaveChangesAsync();
        await transaction.CommitAsync();
        return new ClaimIdentity(leaseId, attemptId);
    }

    private sealed record ClaimIdentity(Guid LeaseId, Guid AttemptId);
}
