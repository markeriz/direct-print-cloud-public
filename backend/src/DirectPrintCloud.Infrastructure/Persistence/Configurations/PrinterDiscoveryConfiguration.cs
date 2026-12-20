using DirectPrintCloud.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DirectPrintCloud.Infrastructure.Persistence.Configurations;

public sealed class PrinterDiscoveryConfiguration : IEntityTypeConfiguration<PrinterDiscovery>
{
    public void Configure(EntityTypeBuilder<PrinterDiscovery> builder)
    {
        builder.ToTable("printer_discovery");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.SystemIdentifier).HasMaxLength(500).IsRequired();
        builder.Property(x => x.DisplayName).HasMaxLength(200).IsRequired();
        builder.Property(x => x.DriverName).HasMaxLength(500);
        builder.Property(x => x.ConnectionType).HasMaxLength(100);
        builder.Property(x => x.CapabilitiesJson).HasColumnType("text");
        builder.Property(x => x.PaperSizesJson).HasColumnType("text");
        builder.HasIndex(x => new { x.OrganizationId, x.AgentId, x.SystemIdentifier }).IsUnique();
        builder.HasIndex(x => new { x.OrganizationId, x.AgentId, x.Available });
        builder.HasOne<DirectPrintCloud.Domain.Entities.Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(Microsoft.EntityFrameworkCore.DeleteBehavior.Cascade);
        builder.HasOne<DirectPrintCloud.Domain.Entities.Agent>().WithMany().HasForeignKey(x => x.AgentId).OnDelete(Microsoft.EntityFrameworkCore.DeleteBehavior.Cascade);
    }
}
