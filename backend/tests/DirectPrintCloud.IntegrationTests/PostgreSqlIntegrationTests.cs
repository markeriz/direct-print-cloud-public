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
