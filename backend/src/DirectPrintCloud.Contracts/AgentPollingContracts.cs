namespace DirectPrintCloud.Contracts;

public sealed record AgentHeartbeatRequest(string? AgentVersion);

public sealed record AgentHeartbeatResponse(
    Guid AgentId,
    Guid OrganizationId,
    string AgentStatus,
    string ApprovalStatus,
    DateTimeOffset ServerTimeUtc,
    DateTimeOffset LastHeartbeatAtUtc,
    int ExpectedHeartbeatIntervalSeconds,
    int OfflineThresholdSeconds);

public sealed record AgentJobClaimedResponse(
    Guid JobId,
    Guid LeaseId,
    Guid AttemptId,
    DateTimeOffset LeaseExpiresAtUtc,
    Guid DocumentId,
    Guid PrinterId,
    int Copies,
    string PaperSize,
    string Orientation,
    string ColorMode,
    string DuplexMode);

public sealed record AgentJobClaimResponse(IReadOnlyList<AgentJobClaimedResponse> Jobs);

public sealed record RenewLeaseRequest(Guid LeaseId, Guid AttemptId);

public sealed record AgentEventRequest(Guid AttemptId, string Status, string? CorrelationId);

public sealed record AgentCompletionRequest(Guid AttemptId);

public sealed record RenewLeaseResponse(DateTimeOffset LeaseExpiresAtUtc);
