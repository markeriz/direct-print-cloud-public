using DirectPrintCloud.Domain.Enums;

namespace DirectPrintCloud.Domain.Entities;

public sealed class Agent
{
    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Organization Organization { get; private set; } = null!;
    public string Name { get; private set; } = string.Empty;
    public string MachineIdentifier { get; private set; } = string.Empty;
    public string CredentialHash { get; private set; } = string.Empty;
    public string? AgentVersion { get; private set; }
    public int CredentialVersion { get; private set; } = 1;
    public bool IsActive { get; private set; } = true;
    public ApprovalStatus ApprovalStatus { get; private set; } = ApprovalStatus.Pending;
    public DateTimeOffset? LastHeartbeatAtUtc { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? RevokedAtUtc { get; private set; }

    private Agent() { }

    public Agent(Guid id, Guid organizationId, string name, string machineIdentifier, string credentialHash)
    {
        Id = id;
        OrganizationId = organizationId;
        Name = name.Trim();
        MachineIdentifier = machineIdentifier.Trim();
        CredentialHash = credentialHash;
    }

    public bool Approve()
    {
        if (ApprovalStatus == ApprovalStatus.Revoked || RevokedAtUtc.HasValue) return false;
        ApprovalStatus = ApprovalStatus.AppApproved;
        IsActive = true;
        UpdatedAtUtc = DateTimeOffset.UtcNow;
        return true;
    }
    public void Reject() { ApprovalStatus = ApprovalStatus.Rejected; IsActive = false; UpdatedAtUtc = DateTimeOffset.UtcNow; }
    public bool Disable(DateTimeOffset now)
    {
        if (ApprovalStatus == ApprovalStatus.Revoked || RevokedAtUtc.HasValue) return false;
        ApprovalStatus = ApprovalStatus.Disabled;
        IsActive = false;
        UpdatedAtUtc = now;
        return true;
    }
    public void Revoke(DateTimeOffset now) { ApprovalStatus = ApprovalStatus.Revoked; IsActive = false; RevokedAtUtc = now; UpdatedAtUtc = now; }
    public void RotateCredential(string credentialHash, DateTimeOffset now) { CredentialHash = credentialHash; CredentialVersion++; UpdatedAtUtc = now; }
    public void Heartbeat(DateTimeOffset now, string? agentVersion = null)
    {
        LastHeartbeatAtUtc = now;
        if (!string.IsNullOrWhiteSpace(agentVersion))
            AgentVersion = agentVersion.Trim();
        UpdatedAtUtc = now;
    }
}
