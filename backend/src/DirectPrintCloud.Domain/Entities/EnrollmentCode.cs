namespace DirectPrintCloud.Domain.Entities;

public sealed class EnrollmentCode
{
    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Organization Organization { get; private set; } = null!;
    public string CodeHash { get; private set; } = string.Empty;
    public DateTimeOffset ExpiresAtUtc { get; private set; }
    public DateTimeOffset? UsedAtUtc { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;

    private EnrollmentCode() { }

    public EnrollmentCode(Guid id, Guid organizationId, string codeHash, DateTimeOffset expiresAtUtc)
    {
        Id = id;
        OrganizationId = organizationId;
        CodeHash = codeHash;
        ExpiresAtUtc = expiresAtUtc;
    }

    public bool IsUsable(DateTimeOffset now) => UsedAtUtc is null && ExpiresAtUtc > now;
    public void MarkUsed(DateTimeOffset now) => UsedAtUtc = now;
}
