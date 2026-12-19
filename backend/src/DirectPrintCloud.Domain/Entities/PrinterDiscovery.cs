namespace DirectPrintCloud.Domain.Entities;

public sealed class PrinterDiscovery
{
    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid AgentId { get; private set; }
    public string SystemIdentifier { get; private set; } = string.Empty;
    public string DisplayName { get; private set; } = string.Empty;
    public string? DriverName { get; private set; }
    public string? ConnectionType { get; private set; }
    public string? CapabilitiesJson { get; private set; }
    public string? PaperSizesJson { get; private set; }
    public bool? SupportsColor { get; private set; }
    public bool? SupportsDuplex { get; private set; }
    public bool IsDefault { get; private set; }
    public bool Available { get; private set; } = true;
    public DateTimeOffset DiscoveredAtUtc { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastSyncedAtUtc { get; private set; } = DateTimeOffset.UtcNow;

    private PrinterDiscovery() { }

    public PrinterDiscovery(Guid id, Guid organizationId, Guid agentId, string systemIdentifier,
        string displayName, string? driverName, string? connectionType, string? capabilitiesJson,
        bool available, DateTimeOffset now, bool isDefault = false, bool? supportsColor = null,
        bool? supportsDuplex = null, string? paperSizesJson = null)
    {
        Id = id;
        OrganizationId = organizationId;
        AgentId = agentId;
        Update(systemIdentifier, displayName, driverName, connectionType, capabilitiesJson, available, now,
            isDefault, supportsColor, supportsDuplex, paperSizesJson);
    }

    public void Update(string systemIdentifier, string displayName, string? driverName, string? connectionType,
        string? capabilitiesJson, bool available, DateTimeOffset now, bool isDefault = false,
        bool? supportsColor = null, bool? supportsDuplex = null, string? paperSizesJson = null)
    {
        SystemIdentifier = systemIdentifier.Trim();
        DisplayName = displayName.Trim();
        DriverName = string.IsNullOrWhiteSpace(driverName) ? null : driverName.Trim();
        ConnectionType = string.IsNullOrWhiteSpace(connectionType) ? null : connectionType.Trim();
        CapabilitiesJson = string.IsNullOrWhiteSpace(capabilitiesJson) ? null : capabilitiesJson;
        PaperSizesJson = string.IsNullOrWhiteSpace(paperSizesJson) ? null : paperSizesJson;
        SupportsColor = supportsColor;
        SupportsDuplex = supportsDuplex;
        IsDefault = isDefault;
        Available = available;
        DiscoveredAtUtc = now;
        LastSyncedAtUtc = now;
    }

    public void MarkUnavailable(DateTimeOffset now)
    {
        Available = false;
        LastSyncedAtUtc = now;
    }
}
