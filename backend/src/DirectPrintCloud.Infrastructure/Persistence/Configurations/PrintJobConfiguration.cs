using DirectPrintCloud.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DirectPrintCloud.Infrastructure.Persistence.Configurations;

public sealed class PrintJobConfiguration : IEntityTypeConfiguration<PrintJob>
{
    public void Configure(EntityTypeBuilder<PrintJob> builder)
    {
        builder.ToTable("print_jobs");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.IdempotencyKey).HasMaxLength(200).IsRequired();
        builder.Property(x => x.PaperSize).HasMaxLength(50).IsRequired();
        builder.Property(x => x.Orientation).HasMaxLength(20).IsRequired();
        builder.Property(x => x.ColorMode).HasMaxLength(20).IsRequired();
        builder.Property(x => x.DuplexMode).HasMaxLength(20).IsRequired();
        builder.Property(x => x.LastErrorCode).HasMaxLength(100);
        builder.Property(x => x.LastErrorMessage).HasMaxLength(2000);
        builder.HasIndex(x => new { x.OrganizationId, x.RequestedByUserId, x.IdempotencyKey }).IsUnique();
        builder.HasIndex(x => new { x.Status, x.Priority, x.CreatedAtUtc });
        builder.HasIndex(x => new { x.AssignedAgentId, x.LeaseExpiresAtUtc });
        builder.HasIndex(x => x.ActiveAttemptId).IsUnique().HasFilter("\"ActiveAttemptId\" IS NOT NULL");
        builder.HasOne(x => x.Organization).WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.Document).WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.Printer).WithMany().HasForeignKey(x => x.PrinterId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.RequestedByUser).WithMany().HasForeignKey(x => x.RequestedByUserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne(x => x.AssignedAgent).WithMany().HasForeignKey(x => x.AssignedAgentId).OnDelete(DeleteBehavior.SetNull);
    }
}
