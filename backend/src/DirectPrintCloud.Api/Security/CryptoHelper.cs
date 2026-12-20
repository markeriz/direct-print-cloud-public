using System.Security.Cryptography;
using System.Text;

namespace DirectPrintCloud.Api.Security;

public static class CryptoHelper
{
    public const string AgentEventIdentityVersion = "directprintcloud-event-v2";

    public static string RandomToken(int bytes = 32) => Convert.ToHexString(RandomNumberGenerator.GetBytes(bytes)).ToLowerInvariant();
    public static string Sha256Hex(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
    public static string Sha256Hex(byte[] value) => Convert.ToHexString(SHA256.HashData(value)).ToLowerInvariant();
    public static async Task<string> Sha256HexAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        stream.Position = 0;
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static string CanonicalSha256(params string?[] parts)
        => Sha256Hex(string.Join('\n', parts.Select(part => part ?? string.Empty)));

    public static string EventIdentitySha256(
        Guid organizationId,
        Guid agentId,
        Guid jobId,
        Guid leaseId,
        Guid attemptId,
        string correlationId,
        string eventStatus,
        string canonicalPayload)
        => Sha256Hex(string.Join('\n',
            AgentEventIdentityVersion,
            organizationId.ToString("D"),
            agentId.ToString("D"),
            jobId.ToString("D"),
            leaseId.ToString("D"),
            attemptId.ToString("D"),
            correlationId,
            eventStatus.Trim().ToUpperInvariant(),
            canonicalPayload));

    public static string EventIdentitySha256(
        Guid organizationId,
        Guid agentId,
        Guid jobId,
        Guid leaseId,
        string correlationId,
        string eventStatus,
        string canonicalPayload)
        => EventIdentitySha256(
            organizationId, agentId, jobId, leaseId, Guid.Empty,
            correlationId, eventStatus, canonicalPayload);
}
