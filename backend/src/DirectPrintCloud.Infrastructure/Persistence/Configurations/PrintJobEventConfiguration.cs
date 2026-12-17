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
        builder.HasIndex(x => new { x.PrintJobId, x.CreatedAtUtc });
        builder.HasOne(x => x.PrintJob).WithMany().HasForeignKey(x => x.PrintJobId).OnDelete(DeleteBehavior.Cascade);
    }
}
