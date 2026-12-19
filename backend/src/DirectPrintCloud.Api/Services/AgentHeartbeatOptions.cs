namespace DirectPrintCloud.Api.Services;

public sealed class AgentHeartbeatOptions
{
    public int ExpectedIntervalSeconds { get; set; } = 300;
    public int OfflineThresholdSeconds { get; set; } = 900;

    public bool IsValid()
        => ExpectedIntervalSeconds is >= 30 and <= 3600
            && OfflineThresholdSeconds >= ExpectedIntervalSeconds
            && OfflineThresholdSeconds <= 86400;

    public string GetStatus(DateTimeOffset? lastHeartbeatAtUtc, DateTimeOffset now)
    {
        if (!lastHeartbeatAtUtc.HasValue)
            return "NeverSeen";
        var age = now - lastHeartbeatAtUtc.Value;
        return age >= TimeSpan.Zero && age <= TimeSpan.FromSeconds(OfflineThresholdSeconds)
            ? "Online"
            : "Offline";
    }
}
