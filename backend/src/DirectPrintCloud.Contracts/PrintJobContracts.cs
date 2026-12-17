namespace DirectPrintCloud.Contracts;

public sealed record CreatePrintJobRequest(Guid DocumentId, Guid PrinterId, int Copies, string PaperSize, string Orientation, string ColorMode, string DuplexMode, int Priority, string IdempotencyKey);
public sealed record PrintJobResponse(Guid Id, Guid OrganizationId, Guid DocumentId, Guid PrinterId, string Status, int Copies, int AttemptCount, DateTimeOffset CreatedAtUtc, DateTimeOffset ExpiresAtUtc);
public sealed record PrintJobEventResponse(Guid Id, string? PreviousStatus, string NewStatus, string EventType, string ActorType, string CorrelationId, DateTimeOffset CreatedAtUtc);
