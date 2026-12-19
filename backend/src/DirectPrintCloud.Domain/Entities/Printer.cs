using DirectPrintCloud.Domain.Enums;

namespace DirectPrintCloud.Domain.Entities;

public sealed class Printer
{
    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Organization Organization { get; private set; } = null!;
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public Guid? AgentId { get; private set; }
    public Agent? Agent { get; private set; }
    public string? ExternalPrinterIdentifier { get; private set; }
    public bool IsActive { get; private set; } = true;
    public ApprovalStatus ApprovalStatus { get; private set; } = ApprovalStatus.Pending;
    public DateTimeOffset CreatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastSeenAtUtc { get; private set; }

    private Printer() { }

    public Printer(Guid id, Guid organizationId, string name, string? description, Guid? agentId, string? externalPrinterIdentifier)
    {
        Id = id;
        OrganizationId = organizationId;
        Name = name.Trim();
        Description = description?.Trim();
        AgentId = agentId;
        ExternalPrinterIdentifier = externalPrinterIdentifier?.Trim();
    }

    public void UpdateConfiguration(string name, string? description, Guid? agentId, string? externalPrinterIdentifier, bool isActive, DateTimeOffset now)
    {
        Name = name.Trim();
        Description = description?.Trim();
        ExternalPrinterIdentifier = externalPrinterIdentifier?.Trim();
        if (isActive) Approve(agentId, now); else Disable(now);
    }

    public void Approve(Guid? agentId, DateTimeOffset now) { ApprovalStatus = ApprovalStatus.AppApproved; IsActive = true; AgentId = agentId; LastSeenAtUtc = now; UpdatedAtUtc = now; }
    public void Reject(DateTimeOffset now) { ApprovalStatus = ApprovalStatus.Rejected; IsActive = false; UpdatedAtUtc = now; }
    public void Disable(DateTimeOffset now) { ApprovalStatus = ApprovalStatus.Disabled; IsActive = false; UpdatedAtUtc = now; }
    public void Observe(DateTimeOffset now) { LastSeenAtUtc = now; UpdatedAtUtc = now; }
}
