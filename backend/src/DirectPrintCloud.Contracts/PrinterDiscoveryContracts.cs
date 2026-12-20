namespace DirectPrintCloud.Contracts;

public sealed record PrinterDiscoveryItem(
    string SystemIdentifier,
    string DisplayName,
    string? DriverName,
    string? ConnectionType,
    string? CapabilitiesJson,
    bool Available,
    bool IsDefault = false,
    bool? SupportsColor = null,
    bool? SupportsDuplex = null,
    string[]? PaperSizes = null,
    string[]? Capabilities = null);

public sealed record PrinterDiscoverySyncRequest(PrinterDiscoveryItem[] Printers);

public sealed record PrinterDiscoverySyncResponse(
    Guid AgentId,
    DateTimeOffset SyncedAtUtc,
    int Received,
    int Created,
    int Updated,
    int MarkedUnavailable);
