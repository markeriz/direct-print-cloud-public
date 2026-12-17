using DirectPrintCloud.Api.Security;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DirectPrintCloud.UnitTests;

[TestClass]
public sealed class PasswordHasherTests
{
    [TestMethod]
    public void Verify_AcceptsSamePassword()
    {
        var hash = PasswordHasher.Hash("StrongPassword123!");
        Assert.IsTrue(PasswordHasher.Verify("StrongPassword123!", hash));
    }

    [TestMethod]
    public void Verify_RejectsDifferentPassword()
    {
        var hash = PasswordHasher.Hash("StrongPassword123!");
        Assert.IsFalse(PasswordHasher.Verify("DifferentPassword123!", hash));
    }
}
