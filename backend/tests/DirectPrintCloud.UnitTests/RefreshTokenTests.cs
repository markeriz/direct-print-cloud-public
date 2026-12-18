using DirectPrintCloud.Domain.Entities;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DirectPrintCloud.UnitTests;

[TestClass]
public sealed class RefreshTokenTests
{
    [TestMethod]
    public void ActiveToken_IsActiveUntilExpiry()
    {
        var now = DateTimeOffset.UtcNow;
        var token = new RefreshToken(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "hash", now.AddMinutes(5), null);

        Assert.IsTrue(token.IsActive(now, TimeSpan.FromMinutes(30)));
        Assert.IsFalse(token.IsActive(now.AddMinutes(31), TimeSpan.FromMinutes(30)));
    }

    [TestMethod]
    public void RevokedToken_IsInactive()
    {
        var now = DateTimeOffset.UtcNow;
        var token = new RefreshToken(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "hash", now.AddMinutes(5), null);
        token.Revoke(now);

        Assert.IsFalse(token.IsActive(now, TimeSpan.FromMinutes(30)));
    }

    [TestMethod]
    public void RotationRecordsReplacement()
    {
        var now = DateTimeOffset.UtcNow;
        var replacementId = Guid.NewGuid();
        var token = new RefreshToken(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "hash", now.AddMinutes(5), null);
        token.Revoke(now, replacementId);

        Assert.AreEqual(replacementId, token.ReplacedByTokenId);
        token.Revoke(now.AddMinutes(1));
        Assert.AreEqual(replacementId, token.ReplacedByTokenId);
    }

    [TestMethod]
    public void SuccessfulUseUpdatesLastUsedUtc()
    {
        var now = DateTimeOffset.UtcNow;
        var later = now.AddMinutes(5);
        var token = new RefreshToken(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "hash", now.AddDays(1), null);

        token.RecordUse(later);

        Assert.AreEqual(later, token.LastUsedAtUtc);
    }

    [TestMethod]
    public void ReplacementInheritsAbsoluteExpiry()
    {
        var now = DateTimeOffset.UtcNow;
        var absoluteExpiry = now.AddDays(10);
        var token = new RefreshToken(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "old", now.AddDays(1), null, absoluteExpiry);
        var replacement = new RefreshToken(Guid.NewGuid(), token.UserId, token.OrganizationId, "new", now.AddDays(1), null, token.AbsoluteExpiresAtUtc);

        Assert.AreEqual(absoluteExpiry, replacement.AbsoluteExpiresAtUtc);
    }

    [TestMethod]
    public void ReplacementInheritsRefreshTokenFamily()
    {
        var now = DateTimeOffset.UtcNow;
        var familyId = Guid.NewGuid();
        var token = new RefreshToken(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "old", now.AddDays(1), null, now.AddDays(10), familyId);
        var replacement = new RefreshToken(Guid.NewGuid(), token.UserId, token.OrganizationId, "new", now.AddDays(1), null, token.AbsoluteExpiresAtUtc, token.FamilyId);

        Assert.AreEqual(familyId, replacement.FamilyId);
    }
}
