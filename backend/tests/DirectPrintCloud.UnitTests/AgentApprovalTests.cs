using DirectPrintCloud.Domain.Entities;
using DirectPrintCloud.Domain.Enums;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DirectPrintCloud.UnitTests;

[TestClass]
public sealed class AgentApprovalTests
{
    [TestMethod]
    public void Approve_ActivatesPendingAgent()
    {
        var agent = CreateAgent();

        Assert.IsTrue(agent.Approve());
        Assert.IsTrue(agent.IsActive);
        Assert.AreEqual(ApprovalStatus.AppApproved, agent.ApprovalStatus);
    }

    [TestMethod]
    public void Approve_DoesNotReactivateRevokedAgent()
    {
        var agent = CreateAgent();
        var revokedAt = DateTimeOffset.UtcNow;
        agent.Revoke(revokedAt);

        Assert.IsFalse(agent.Approve());
        Assert.IsFalse(agent.IsActive);
        Assert.AreEqual(ApprovalStatus.Revoked, agent.ApprovalStatus);
        Assert.AreEqual(revokedAt, agent.RevokedAtUtc);
    }

    [TestMethod]
    public void Disable_MakesAgentInactiveAndPreservesCredential()
    {
        var agent = CreateAgent();
        agent.Approve();
        var credentialHash = agent.CredentialHash;
        var now = DateTimeOffset.UtcNow;

        Assert.IsTrue(agent.Disable(now));
        Assert.IsFalse(agent.IsActive);
        Assert.AreEqual(ApprovalStatus.Disabled, agent.ApprovalStatus);
        Assert.AreEqual(credentialHash, agent.CredentialHash);
    }

    private static Agent CreateAgent()
    {
        return new Agent(Guid.NewGuid(), Guid.NewGuid(), "Agent", "machine-01", "credential-hash");
    }
}
