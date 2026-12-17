namespace DirectPrintCloud.Contracts;

public sealed record CreateEnrollmentCodeResponse(Guid Id, string Code, DateTimeOffset ExpiresAtUtc);
public sealed record AgentEnrollRequest(string Code, string Name, string MachineIdentifier);
public sealed record AgentEnrollResponse(Guid AgentId, string Credential);
public sealed record AgentResponse(Guid Id, string Name, string MachineIdentifier, bool IsActive, string ApprovalStatus, int CredentialVersion, DateTimeOffset? LastHeartbeatAtUtc);
public sealed record RotateAgentCredentialResponse(Guid AgentId, string Credential);
