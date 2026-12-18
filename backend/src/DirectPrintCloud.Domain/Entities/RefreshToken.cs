namespace DirectPrintCloud.Domain.Entities;

public sealed class RefreshToken
{
    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid FamilyId { get; private set; }
    public User User { get; private set; } = null!;
    public string TokenHash { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAtUtc { get; private set; }
    public DateTimeOffset AbsoluteExpiresAtUtc { get; private set; }
    public DateTimeOffset? RevokedAtUtc { get; private set; }
    public Guid? ReplacedByTokenId { get; private set; }
    public DateTimeOffset LastUsedAtUtc { get; private set; }
    public string? CreatedByIpHash { get; private set; }

    private RefreshToken() { }

    public RefreshToken(
        Guid id,
        Guid userId,
        Guid organizationId,
        string tokenHash,
        DateTimeOffset expiresAtUtc,
        string? createdByIpHash,
        DateTimeOffset? absoluteExpiresAtUtc = null,
        Guid? familyId = null,
        DateTimeOffset? createdAtUtc = null)
    {
        Id = id;
        UserId = userId;
        OrganizationId = organizationId;
        FamilyId = familyId ?? Guid.NewGuid();
        TokenHash = tokenHash;
        CreatedAtUtc = createdAtUtc ?? DateTimeOffset.UtcNow;
        ExpiresAtUtc = expiresAtUtc;
        AbsoluteExpiresAtUtc = absoluteExpiresAtUtc ?? expiresAtUtc;
        LastUsedAtUtc = DateTimeOffset.UtcNow;
        CreatedByIpHash = createdByIpHash;
    }

    public bool IsActive(DateTimeOffset now, TimeSpan idleTimeout)
        => RevokedAtUtc is null
            && ExpiresAtUtc > now
            && AbsoluteExpiresAtUtc > now
            && LastUsedAtUtc.Add(idleTimeout) > now;

    public void RecordUse(DateTimeOffset now) => LastUsedAtUtc = now;
    public void Revoke(DateTimeOffset now, Guid? replacedByTokenId = null)
    {
        if (RevokedAtUtc is not null) return;
        RevokedAtUtc = now;
        ReplacedByTokenId = replacedByTokenId;
    }
}
