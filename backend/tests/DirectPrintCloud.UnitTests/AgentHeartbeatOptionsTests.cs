using DirectPrintCloud.Api.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DirectPrintCloud.UnitTests;

[TestClass]
public sealed class AgentHeartbeatOptionsTests
{
    [TestMethod]
    public void DefaultsDefineFiveMinuteHeartbeatAndFifteenMinuteOfflineThreshold()
    {
        var options = new AgentHeartbeatOptions();

        Assert.IsTrue(options.IsValid());
        Assert.AreEqual(300, options.ExpectedIntervalSeconds);
        Assert.AreEqual(900, options.OfflineThresholdSeconds);
        Assert.AreEqual("NeverSeen", options.GetStatus(null, DateTimeOffset.UtcNow));
    }

    [TestMethod]
    public void StatusUsesServerTimeAndConfiguredOfflineThreshold()
    {
        var options = new AgentHeartbeatOptions
        {
            ExpectedIntervalSeconds = 120,
            OfflineThresholdSeconds = 600
        };
        var now = new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);

        Assert.AreEqual("Online", options.GetStatus(now.AddMinutes(-10), now));
        Assert.AreEqual("Offline", options.GetStatus(now.AddMinutes(-10).AddTicks(-1), now));
        Assert.AreEqual("Offline", options.GetStatus(now.AddTicks(1), now));
    }

    [TestMethod]
    public void InvalidHeartbeatIntervalsAreRejected()
    {
        Assert.IsFalse(new AgentHeartbeatOptions { ExpectedIntervalSeconds = 10 }.IsValid());
        Assert.IsFalse(new AgentHeartbeatOptions { ExpectedIntervalSeconds = 600, OfflineThresholdSeconds = 300 }.IsValid());
        Assert.IsFalse(new AgentHeartbeatOptions { OfflineThresholdSeconds = 90000 }.IsValid());
    }
}
