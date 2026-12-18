using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace DirectPrintCloud.Api.Security;

public sealed class TokenService(IConfiguration configuration)
{
    public (string Token, DateTimeOffset ExpiresAtUtc) CreateAccessToken(
        Guid userId,
        Guid organizationId,
        DateTimeOffset issuedAtUtc)
    {
        var signingKey = configuration["Jwt:SigningKey"] ?? throw new InvalidOperationException("JWT signing key is not configured.");
        var issuer = configuration["Jwt:Issuer"] ?? "DirectPrintCloud";
        var audience = configuration["Jwt:Audience"] ?? "DirectPrintCloud.Api";
        var expiresAtUtc = issuedAtUtc.AddMinutes(15);
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)), SecurityAlgorithms.HmacSha256);
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new Claim("organization_id", organizationId.ToString()),
            new Claim("session_issued_at_utc_ticks", issuedAtUtc.UtcDateTime.Ticks.ToString(CultureInfo.InvariantCulture)),
            new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N"))
        };
        var jwt = new JwtSecurityToken(issuer, audience, claims, expires: expiresAtUtc.UtcDateTime, signingCredentials: credentials);
        return (new JwtSecurityTokenHandler().WriteToken(jwt), expiresAtUtc);
    }
}
