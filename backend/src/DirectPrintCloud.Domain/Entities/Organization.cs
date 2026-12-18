namespace DirectPrintCloud.Domain.Entities;

public sealed class Organization
{
    public Guid Id { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string Slug { get; private set; } = string.Empty;
    public bool IsActive { get; private set; } = true;
    public DateTimeOffset? LastDeactivatedAtUtc { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;

    private Organization() { }

    public Organization(Guid id, string name, string slug)
    {
        Id = id;
        SetName(name);
        Slug = slug.Trim().ToLowerInvariant();
    }

    public void SetName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Organization name is required.", nameof(name));
        Name = name.Trim();
        UpdatedAtUtc = DateTimeOffset.UtcNow;
    }

    public void SetActive(bool active)
    {
        if (IsActive && !active)
            LastDeactivatedAtUtc = DateTimeOffset.UtcNow;
        IsActive = active;
        UpdatedAtUtc = DateTimeOffset.UtcNow;
    }
}
