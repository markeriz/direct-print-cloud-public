using DirectPrintCloud.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DirectPrintCloud.Infrastructure.Persistence.Configurations;

public sealed class AgentConfiguration : IEntityTypeConfiguration<Agent>
{
    public void Configure(EntityTypeBuilder<Agent> builder)
    {
        builder.ToTable("agents");
        builder.HasKey(x => x.Id);
        builder.Property(x => x.Name).HasMaxLength(200).IsRequired();
        builder.Property(x => x.MachineIdentifier).HasMaxLength(500).IsRequired();
        builder.Property(x => x.CredentialHash).HasMaxLength(128).IsRequired();
        builder.Property(x => x.AgentVersion).HasMaxLength(100);
        builder.HasIndex(x => new { x.OrganizationId, x.MachineIdentifier }).IsUnique();
        builder.HasOne(x => x.Organization).WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Restrict);
    }
}
