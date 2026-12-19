using DirectPrintCloud.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace DirectPrintCloud.Infrastructure.Persistence;

public sealed class DirectPrintCloudDbContext : DbContext
{
    public DirectPrintCloudDbContext(DbContextOptions<DirectPrintCloudDbContext> options) : base(options) { }

    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<User> Users => Set<User>();
    public DbSet<OrganizationMembership> OrganizationMemberships => Set<OrganizationMembership>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Printer> Printers => Set<Printer>();
    public DbSet<Agent> Agents => Set<Agent>();
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<EnrollmentCode> EnrollmentCodes => Set<EnrollmentCode>();
    public DbSet<PrintJob> PrintJobs => Set<PrintJob>();
    public DbSet<PrintJobEvent> PrintJobEvents => Set<PrintJobEvent>();
    public DbSet<PrinterDiscovery> PrinterDiscoveries => Set<PrinterDiscovery>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(DirectPrintCloudDbContext).Assembly);
        base.OnModelCreating(modelBuilder);
    }
}
