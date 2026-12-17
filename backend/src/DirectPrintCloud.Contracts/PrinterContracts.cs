namespace DirectPrintCloud.Contracts;

public sealed record PrinterResponse(Guid Id, string Name, string? Description, Guid? AgentId, string? ExternalPrinterIdentifier, bool IsActive, string ApprovalStatus);
public sealed record CreatePrinterRequest(string Name, string? Description, Guid? AgentId, string? ExternalPrinterIdentifier);
public sealed record UpdatePrinterRequest(string Name, string? Description, Guid? AgentId, string? ExternalPrinterIdentifier, bool IsActive);
