using DirectPrintCloud.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DirectPrintCloud.Infrastructure.Persistence.Configurations;

public sealed class PrintJobEventConfiguration : IEntityTypeConfiguration<PrintJobEvent>
{
    public void Configure(EntityTypeBuilder<PrintJobEvent> builder)
    {
        builder.ToTable("print_job_events");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.EventType).HasMaxLength(100).IsRequired();
        builder.Property(x => x.ActorType).HasMaxLength(50).IsRequired();
        builder.Property(x => x.CorrelationId).HasMaxLength(100).IsRequired();
        builder.Property(x => x.CorrelationPayloadHash).HasMaxLength(64);
        builder.Property(x => x.CorrelationIdentityVersion).HasMaxLength(32);
        builder.HasIndex(x => new { x.PrintJobId, x.CreatedAtUtc });
        builder.HasIndex(x => new { x.PrintJobId, x.CorrelationId }).IsUnique();
        builder.HasIndex(x => new { x.PrintJobId, x.AttemptId });
        builder.HasOne(x => x.PrintJob).WithMany().HasForeignKey(x => x.PrintJobId).OnDelete(DeleteBehavior.Cascade);
    }
}
