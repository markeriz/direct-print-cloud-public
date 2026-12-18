using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using DirectPrintCloud.Api.Security;
using DirectPrintCloud.Contracts;
using DirectPrintCloud.Domain.Entities;
using DirectPrintCloud.Domain.Enums;
using DirectPrintCloud.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Hosting;

namespace DirectPrintCloud.Api.Controllers;

[ApiController]
[Route("api/v1/auth")]
public sealed class AuthController(DirectPrintCloudDbContext db, TokenService tokens, IConfiguration configuration, IAntiforgery antiforgery, IWebHostEnvironment environment) : ControllerBase
{
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request, CancellationToken cancellationToken)
    {
        if (!TryValidate(request, out var error))
        {
            foreach (var item in error) ModelState.AddModelError(item.Key, item.Value.FirstOrDefault() ?? "Invalid value.");
            return ValidationProblem(ModelState);
        }
        var normalizedEmail = request.Email.Trim().ToUpperInvariant();
        if (await db.Users.AnyAsync(x => x.NormalizedEmail == normalizedEmail, cancellationToken))
            return Problem("An account with this email already exists.", statusCode: 409, title: "Registration conflict");

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var userId = Guid.NewGuid();
        var orgId = Guid.NewGuid();
        var slug = CreateSlug(request.OrganizationName);
        if (await db.Organizations.AnyAsync(x => x.Slug == slug, cancellationToken))
            return Problem("The organization slug is already in use.", statusCode: 409, title: "Registration conflict");

        var user = new User(userId, request.Email.Trim(), normalizedEmail, PasswordHasher.Hash(request.Password), request.DisplayName.Trim());
        var organization = new Organization(orgId, request.OrganizationName, slug);
        var membership = new OrganizationMembership(Guid.NewGuid(), orgId, userId, OrganizationRole.Owner);
        db.Users.Add(user);
        db.Organizations.Add(organization);
        db.OrganizationMemberships.Add(membership);
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), orgId, userId, null, "organization.registered", "Organization", orgId, HttpContext.TraceIdentifier, null));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return await IssueSessionAsync(user, organization, cancellationToken);
    }

    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request, CancellationToken cancellationToken)
    {
        var normalizedEmail = request.Email.Trim().ToUpperInvariant();
        var user = await db.Users.SingleOrDefaultAsync(x => x.NormalizedEmail == normalizedEmail, cancellationToken);
        if (user is null || !user.IsActive || !PasswordHasher.Verify(request.Password, user.PasswordHash))
            return Problem("Invalid email or password.", statusCode: 401, title: "Authentication failed");

        var memberships = await db.OrganizationMemberships.Include(x => x.Organization)
            .Where(x => x.UserId == user.Id && x.IsActive && x.Organization.IsActive).ToListAsync(cancellationToken);
        if (memberships.Count == 0)
            return Problem("No active organization membership.", statusCode: 403, title: "Forbidden");

        Guid organizationId;
        if (OrganizationContext.TryGetOrganizationId(Request, out var requested))
        {
            if (!memberships.Any(x => x.OrganizationId == requested))
                return Problem("Organization access denied.", statusCode: 403, title: "Forbidden");
            organizationId = requested;
        }
        else
        {
            organizationId = memberships[0].OrganizationId;
        }

        user.RecordLogin(DateTimeOffset.UtcNow);
        await db.SaveChangesAsync(cancellationToken);
        var organization = memberships.Single(x => x.OrganizationId == organizationId).Organization;
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), organizationId, user.Id, null, "auth.login", "User", user.Id, HttpContext.TraceIdentifier, null));
        await db.SaveChangesAsync(cancellationToken);
        return await IssueSessionAsync(user, organization, cancellationToken);
    }

    [AllowAnonymous]
    [HttpPost("refresh")]
    public async Task<IActionResult> Refresh(CancellationToken cancellationToken)
    {
        if (!await antiforgery.IsRequestValidAsync(HttpContext))
            return Problem("CSRF validation failed.", statusCode: 400, title: "Bad request");

        var raw = Request.Cookies["refresh_token"];
        if (string.IsNullOrWhiteSpace(raw))
            return Problem("Refresh session is missing.", statusCode: 401, title: "Authentication failed");

        var hash = CryptoHelper.Sha256Hex(raw);
        var now = DateTimeOffset.UtcNow;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var oldToken = await db.RefreshTokens
            .FromSqlInterpolated($"SELECT * FROM refresh_tokens WHERE \"TokenHash\" = {hash} FOR UPDATE")
            .Include(x => x.User)
            .SingleOrDefaultAsync(cancellationToken);

        if (oldToken is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Problem("Refresh token is invalid.", statusCode: 401, title: "Authentication failed");
        }

        if (oldToken.ExpiresAtUtc <= now)
        {
            oldToken.Revoke(now);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Problem("Refresh token is expired.", statusCode: 401, title: "Authentication failed");
        }

        if (oldToken.AbsoluteExpiresAtUtc <= now)
        {
            oldToken.Revoke(now);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Problem("Refresh session absolute lifetime expired.", statusCode: 401, title: "Authentication failed");
        }

        var idleMinutes = Math.Clamp(configuration.GetValue("RefreshTokens:IdleTimeoutMinutes", 480), 1, 43200);
        if (oldToken.LastUsedAtUtc.AddMinutes(idleMinutes) <= now)
        {
            oldToken.Revoke(now);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Problem("Refresh session idle timeout.", statusCode: 401, title: "Authentication failed");
        }

        if (!oldToken.IsActive(now, TimeSpan.FromMinutes(idleMinutes)))
        {
            if (oldToken.RevokedAtUtc is not null && oldToken.ReplacedByTokenId is not null)
            {
                foreach (var token in await db.RefreshTokens.Where(x => x.UserId == oldToken.UserId && x.RevokedAtUtc == null).ToListAsync(cancellationToken))
                    token.Revoke(now);
            }
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Problem(oldToken.ReplacedByTokenId is not null
                ? "Refresh token reuse detected."
                : "Refresh token is revoked.",
                statusCode: 401, title: "Authentication failed");
        }

        var membership = await db.OrganizationMemberships
            .Include(x => x.Organization)
            .SingleOrDefaultAsync(x => x.UserId == oldToken.UserId
                && x.OrganizationId == oldToken.OrganizationId
                && x.IsActive
                && x.Organization.IsActive, cancellationToken);
        if (membership is null) return Problem("No active organization membership.", statusCode: 403, title: "Forbidden");

        var replacementRaw = CryptoHelper.RandomToken();
        var replacement = new RefreshToken(Guid.NewGuid(), oldToken.UserId, oldToken.OrganizationId, CryptoHelper.Sha256Hex(replacementRaw),
            now.AddDays(Math.Clamp(configuration.GetValue("RefreshTokens:LifetimeDays", 30), 1, 365)), null, oldToken.AbsoluteExpiresAtUtc);
        replacement.RecordUse(now);
        db.RefreshTokens.Add(replacement);
        oldToken.Revoke(now, replacement.Id);
        oldToken.RecordUse(now);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        var access = tokens.CreateAccessToken(oldToken.UserId, membership.OrganizationId);
        SetRefreshCookie(replacementRaw);
        return Ok(new AuthResponse(oldToken.UserId, access.Token, access.ExpiresAtUtc));
    }

    [AllowAnonymous]
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(CancellationToken cancellationToken)
    {
        if (!await antiforgery.IsRequestValidAsync(HttpContext))
            return Problem("CSRF validation failed.", statusCode: 400, title: "Bad request");
        var raw = Request.Cookies["refresh_token"];
        if (!string.IsNullOrWhiteSpace(raw))
        {
            var hash = CryptoHelper.Sha256Hex(raw);
            var token = await db.RefreshTokens.SingleOrDefaultAsync(x => x.TokenHash == hash, cancellationToken);
            if (token is not null) token.Revoke(DateTimeOffset.UtcNow);
            await db.SaveChangesAsync(cancellationToken);
        }
        Response.Cookies.Delete("refresh_token", RefreshCookieOptions(delete: true));
        return NoContent();
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<IActionResult> Me(CancellationToken cancellationToken)
    {
        var userIdValue = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(userIdValue, out var userId)) return Unauthorized();
        var user = await db.Users.FindAsync(new object[] { userId }, cancellationToken);
        if (user is null) return Unauthorized();
        return Ok(new CurrentUserResponse(user.Id, user.Email, user.DisplayName));
    }

    private async Task<IActionResult> IssueSessionAsync(User user, Organization organization, CancellationToken cancellationToken)
    {
        var raw = CryptoHelper.RandomToken();
        var lifetime = Math.Clamp(configuration.GetValue("RefreshTokens:LifetimeDays", 30), 1, 365);
        var refresh = new RefreshToken(Guid.NewGuid(), user.Id, organization.Id, CryptoHelper.Sha256Hex(raw), DateTimeOffset.UtcNow.AddDays(lifetime), null);
        db.RefreshTokens.Add(refresh);
        await db.SaveChangesAsync(cancellationToken);
        var access = tokens.CreateAccessToken(user.Id, organization.Id);
        SetRefreshCookie(raw);
        return Ok(new AuthResponse(user.Id, access.Token, access.ExpiresAtUtc));
    }

    private void SetRefreshCookie(string raw)
    {
        Response.Cookies.Append("refresh_token", raw, RefreshCookieOptions());
    }

    private CookieOptions RefreshCookieOptions(bool delete = false)
    {
        return new CookieOptions
        {
            HttpOnly = true,
            Secure = Request.IsHttps || !environment.IsDevelopment(),
            SameSite = SameSiteMode.Strict,
            Path = "/api/v1/auth",
            Expires = delete ? DateTimeOffset.UnixEpoch : DateTimeOffset.UtcNow.AddDays(Math.Clamp(configuration.GetValue("RefreshTokens:LifetimeDays", 30), 1, 365))
        };
    }

    private static bool TryValidate(RegisterRequest request, out Dictionary<string, string[]> error)
    {
        error = new Dictionary<string, string[]>();
        if (string.IsNullOrWhiteSpace(request.Email) || !new EmailAddressAttribute().IsValid(request.Email)) error["email"] = ["A valid email is required."];
        if (string.IsNullOrWhiteSpace(request.DisplayName) || request.DisplayName.Length > 200) error["displayName"] = ["Display name is required and must be 200 characters or fewer."];
        if (string.IsNullOrWhiteSpace(request.OrganizationName) || request.OrganizationName.Length > 200) error["organizationName"] = ["Organization name is required and must be 200 characters or fewer."];
        if (request.Password.Length < 12 || !request.Password.Any(char.IsUpper) || !request.Password.Any(char.IsDigit)) error["password"] = ["Password must be at least 12 characters and include an uppercase letter and digit."];
        return error.Count == 0;
    }

    private static string CreateSlug(string name)
    {
        var slug = new string(name.Trim().ToLowerInvariant().Where(ch => char.IsLetterOrDigit(ch) || ch == '-').ToArray());
        return string.IsNullOrWhiteSpace(slug) ? $"org-{Guid.NewGuid():N}" : slug.Replace("--", "-");
    }
}
