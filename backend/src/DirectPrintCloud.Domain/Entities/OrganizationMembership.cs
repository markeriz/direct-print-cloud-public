using DirectPrintCloud.Domain.Enums;

namespace DirectPrintCloud.Domain.Entities;

public sealed class OrganizationMembership
{
    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Organization Organization { get; private set; } = null!;
    public Guid UserId { get; private set; }
    public User User { get; private set; } = null!;
    public OrganizationRole Role { get; private set; }
    public bool IsActive { get; private set; } = true;
    public DateTimeOffset? LastDeactivatedAtUtc { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;

    private OrganizationMembership() { }

    public OrganizationMembership(Guid id, Guid organizationId, Guid userId, OrganizationRole role)
    {
        Id = id;
        OrganizationId = organizationId;
        UserId = userId;
        Role = role;
    }

    public void SetRole(OrganizationRole role) => Role = role;
    public void SetActive(bool active)
    {
        if (IsActive && !active)
            LastDeactivatedAtUtc = DateTimeOffset.UtcNow;
        IsActive = active;
    }
}
