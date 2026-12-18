namespace DirectPrintCloud.Domain.Entities;

public sealed class User
{
    public Guid Id { get; private set; }
    public string Email { get; private set; } = string.Empty;
    public string NormalizedEmail { get; private set; } = string.Empty;
    public string PasswordHash { get; private set; } = string.Empty;
    public string DisplayName { get; private set; } = string.Empty;
    public bool IsActive { get; private set; } = true;
    public DateTimeOffset? LastDeactivatedAtUtc { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastLoginAtUtc { get; private set; }

    private User() { }

    public User(Guid id, string email, string normalizedEmail, string passwordHash, string displayName)
    {
        Id = id;
        Email = email.Trim();
        NormalizedEmail = normalizedEmail.Trim();
        PasswordHash = passwordHash;
        DisplayName = displayName.Trim();
    }

    public void SetPasswordHash(string passwordHash) { PasswordHash = passwordHash; UpdatedAtUtc = DateTimeOffset.UtcNow; }
    public void RecordLogin(DateTimeOffset atUtc) { LastLoginAtUtc = atUtc; UpdatedAtUtc = atUtc; }
    public void SetActive(bool active)
    {
        var now = DateTimeOffset.UtcNow;
        if (IsActive && !active)
            LastDeactivatedAtUtc = now;
        IsActive = active;
        UpdatedAtUtc = now;
    }
}
