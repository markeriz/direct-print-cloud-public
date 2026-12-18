using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Collections.Concurrent;
using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using DirectPrintCloud.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Npgsql;

namespace DirectPrintCloud.IntegrationTests;

[TestClass]
[DoNotParallelize]
public sealed class AuthenticationHttpTests
{
    private static readonly ConcurrentDictionary<Guid, Guid> CreatedTestAccounts = new();
    private const string TestSigningKey = "stage6b-http-test-signing-key-32bytes-minimum";

    private static string ConnectionString()
    {
        var value = Environment.GetEnvironmentVariable("ConnectionStrings__TestDatabase");
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException("ConnectionStrings__TestDatabase is required.");
        return value;
    }

    [TestCleanup]
    public async Task RemoveCreatedTestAccounts()
    {
        if (CreatedTestAccounts.IsEmpty) return;

        await using var db = await OpenDbAsync();
        foreach (var (userId, organizationId) in CreatedTestAccounts.ToArray())
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM audit_events WHERE \"OrganizationId\" = {organizationId} OR \"ActorUserId\" = {userId}");
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM organizations WHERE \"Id\" = {organizationId}");
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM users WHERE \"Id\" = {userId}");
            CreatedTestAccounts.TryRemove(userId, out _);
        }
    }

    [TestMethod]
    public async Task CsrfRefreshAndLogout_AllRequiredCases()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var session = await CreateSessionAsync(factory);

        Assert.AreEqual(HttpStatusCode.BadRequest, (await SendRefreshAsync(factory, session, null)).StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, (await SendRefreshAsync(factory, session, "invalid")).StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, (await SendLogoutAsync(factory, session, null)).StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest, (await SendLogoutAsync(factory, session, "invalid")).StatusCode);
        await AssertSessionUnchangedAsync(session);

        Assert.AreEqual(HttpStatusCode.OK,
            (await SendRefreshAsync(factory, session, session.Csrf.RequestToken)).StatusCode);

        var validLogout = await SendLogoutAsync(factory, session, session.Csrf.RequestToken);
        Assert.AreEqual(HttpStatusCode.NoContent, validLogout.StatusCode);
    }

    [TestMethod]
    public async Task LoginAndRegistration_RequireValidCsrfWithoutRejectedSideEffects()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var session = await CreateSessionAsync(factory);

        var csrfClient = CreateClient(factory);
        var csrf = await GetCsrfAsync(csrfClient);
        var userEmail = $"csrf-{Guid.NewGuid():N}@example.invalid";
        var registerRequest = new
        {
            email = userEmail,
            password = "Stage6BPass1",
            displayName = "CSRF Test",
            organizationName = $"CSRF Org {Guid.NewGuid():N}"
        };
        Assert.AreEqual(HttpStatusCode.BadRequest,
            (await SendRegisterAsync(csrfClient, csrf, registerRequest, null)).StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest,
            (await SendRegisterAsync(csrfClient, csrf, registerRequest, "invalid")).StatusCode);
        await using (var db = await OpenDbAsync())
            Assert.IsFalse(await db.Users.AnyAsync(x => x.NormalizedEmail == userEmail.ToUpperInvariant()));

        Assert.AreEqual(HttpStatusCode.BadRequest,
            (await SendLoginAsync(csrfClient, session, csrf, null)).StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest,
            (await SendLoginAsync(csrfClient, session, csrf, "invalid")).StatusCode);
        await AssertSessionUnchangedAsync(session);
        await using (var db = await OpenDbAsync())
            Assert.IsNull((await db.Users.SingleAsync(x => x.NormalizedEmail == session.Email.ToUpperInvariant())).LastLoginAtUtc);

        var validLogin = await SendLoginAsync(csrfClient, session, csrf, csrf.RequestToken);
        Assert.AreEqual(HttpStatusCode.OK, validLogin.StatusCode);
        var loginCookie = ExtractCookie(validLogin, "refresh_token");
        await using (var db = await OpenDbAsync())
        {
            var user = await db.Users.SingleAsync(x => x.NormalizedEmail == session.Email.ToUpperInvariant());
            Assert.IsNotNull(user.LastLoginAtUtc);
            Assert.IsTrue(await db.RefreshTokens.AnyAsync(x =>
                x.TokenHash == DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(loginCookie)));
        }
    }

    [TestMethod]
    public async Task RefreshReuse_OldCookieRejectedAndFamilyRevoked()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var session = await CreateSessionAsync(factory);
        var independentSession = await LoginSessionAsync(factory, session);
        var oldCookie = session.RefreshCookie;

        var rotated = await SendRefreshAsync(factory, session, session.Csrf.RequestToken);
        Assert.AreEqual(HttpStatusCode.OK, rotated.StatusCode);
        var replacement = ExtractCookie(rotated, "refresh_token");

        var reusedOld = await SendRefreshAsync(factory, session with { RefreshCookie = oldCookie }, session.Csrf.RequestToken);
        Assert.AreEqual(HttpStatusCode.Unauthorized, reusedOld.StatusCode);

        await using var db = await OpenDbAsync();
        var oldHash = DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(oldCookie);
        var oldToken = await db.RefreshTokens.SingleAsync(x => x.TokenHash == oldHash);
        Assert.IsNotNull(oldToken.RevokedAtUtc);

        var replacementHash = DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(replacement);
        var replacementToken = await db.RefreshTokens.SingleAsync(x => x.TokenHash == replacementHash);
        Assert.IsNotNull(replacementToken.RevokedAtUtc);

        var independentHash = DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(independentSession.RefreshCookie);
        var independentToken = await db.RefreshTokens.SingleAsync(x => x.TokenHash == independentHash);
        Assert.IsNull(independentToken.RevokedAtUtc, "Reuse detection must not revoke another browser session.");
    }

    [TestMethod]
    public async Task RefreshReuse_ConcurrentOldCookieAttemptsCannotCreateSession()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var session = await CreateSessionAsync(factory);
        var oldCookie = session.RefreshCookie;

        var rotated = await SendRefreshAsync(factory, session, session.Csrf.RequestToken);
        Assert.AreEqual(HttpStatusCode.OK, rotated.StatusCode);

        var oldSession = session with { RefreshCookie = oldCookie };
        var first = SendRefreshAsync(factory, oldSession, session.Csrf.RequestToken);
        var second = SendRefreshAsync(factory, oldSession, session.Csrf.RequestToken);
        var responses = await Task.WhenAll(first, second);

        Assert.IsTrue(responses.All(x => x.StatusCode == HttpStatusCode.Unauthorized));
        var oldHash = DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(oldCookie);
        await using var db = await OpenDbAsync();
        var oldToken = await db.RefreshTokens.SingleAsync(x => x.TokenHash == oldHash);
        var family = await db.RefreshTokens.Where(x => x.FamilyId == oldToken.FamilyId).ToListAsync();
        Assert.AreEqual(2, family.Count);
        Assert.IsTrue(family.All(x => x.RevokedAtUtc.HasValue));
    }

    [TestMethod]
    public async Task RefreshReuseRacingWithCurrentSuccessor_RevokesEntireFamily()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var session = await CreateSessionAsync(factory);
        var firstRotation = await SendRefreshAsync(factory, session, session.Csrf.RequestToken);
        Assert.AreEqual(HttpStatusCode.OK, firstRotation.StatusCode);
        var currentCookie = ExtractCookie(firstRotation, "refresh_token");
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<HttpResponseMessage> ReuseOldCookieAsync()
        {
            await start.Task;
            return await SendRefreshAsync(factory, session, session.Csrf.RequestToken);
        }

        async Task<HttpResponseMessage> RefreshCurrentCookieAsync()
        {
            await start.Task;
            return await SendRefreshAsync(factory, session with { RefreshCookie = currentCookie }, session.Csrf.RequestToken);
        }

        var reuseTask = ReuseOldCookieAsync();
        var refreshTask = RefreshCurrentCookieAsync();
        start.SetResult();
        var reuse = await reuseTask;
        var refresh = await refreshTask;

        Assert.AreEqual(HttpStatusCode.Unauthorized, reuse.StatusCode);
        Assert.IsTrue(refresh.StatusCode is HttpStatusCode.OK or HttpStatusCode.Unauthorized);
        var originalHash = DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(session.RefreshCookie);
        await using (var db = await OpenDbAsync())
        {
            var original = await db.RefreshTokens.SingleAsync(x => x.TokenHash == originalHash);
            var family = await db.RefreshTokens.Where(x => x.FamilyId == original.FamilyId).ToListAsync();
            Assert.IsTrue(family.All(x => x.RevokedAtUtc.HasValue),
                "A reuse detection must revoke successors created concurrently in the same family.");
        }

        if (refresh.StatusCode == HttpStatusCode.OK)
        {
            var latestCookie = ExtractCookie(refresh, "refresh_token");
            Assert.AreEqual(HttpStatusCode.Unauthorized,
                (await SendRefreshAsync(factory, session with { RefreshCookie = latestCookie }, session.Csrf.RequestToken)).StatusCode);
        }
    }

    [TestMethod]
    public async Task RefreshExpiration_IdleAndAbsoluteRejection()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var idleSession = await CreateSessionAsync(factory);
        await using (var db = await OpenDbAsync())
        {
            var hash = DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(idleSession.RefreshCookie);
            var now = DateTimeOffset.UtcNow;
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE refresh_tokens SET \"LastUsedAtUtc\" = {now.AddHours(-9)} WHERE \"TokenHash\" = {hash}");
        }
        Assert.AreEqual(HttpStatusCode.Unauthorized,
            (await SendRefreshAsync(factory, idleSession, idleSession.Csrf.RequestToken)).StatusCode);
        await AssertTokenRevokedAsync(idleSession.RefreshCookie);

        var absoluteSession = await CreateSessionAsync(factory);
        await using (var db = await OpenDbAsync())
        {
            var hash = DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(absoluteSession.RefreshCookie);
            var now = DateTimeOffset.UtcNow;
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE refresh_tokens SET \"AbsoluteExpiresAtUtc\" = {now.AddMinutes(-1)}, \"ExpiresAtUtc\" = {now.AddMinutes(-1)} WHERE \"TokenHash\" = {hash}");
        }
        Assert.AreEqual(HttpStatusCode.Unauthorized,
            (await SendRefreshAsync(factory, absoluteSession, absoluteSession.Csrf.RequestToken)).StatusCode);
        await AssertTokenRevokedAsync(absoluteSession.RefreshCookie);
    }

    [TestMethod]
    public async Task RefreshReplacement_InheritsAbsoluteExpiration()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var session = await CreateSessionAsync(factory);
        await using var db = await OpenDbAsync();
        var oldHash = DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(session.RefreshCookie);
        var oldToken = await db.RefreshTokens.SingleAsync(x => x.TokenHash == oldHash);

        var rotated = await SendRefreshAsync(factory, session, session.Csrf.RequestToken);
        Assert.AreEqual(HttpStatusCode.OK, rotated.StatusCode);
        await AssertRefreshCredentialNotInJsonAsync(rotated);
        var replacementCookie = ExtractCookie(rotated, "refresh_token");
        var replacementHash = DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(replacementCookie);
        var replacement = await db.RefreshTokens.SingleAsync(x => x.TokenHash == replacementHash);
        Assert.AreEqual(oldToken.AbsoluteExpiresAtUtc, replacement.AbsoluteExpiresAtUtc);
    }

    [TestMethod]
    public async Task OrganizationIsolation_CrossOrganizationAccessAndLogout()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var a = await CreateSessionAsync(factory);
        var b = await CreateSessionAsync(factory);
        Assert.AreNotEqual(a.OrganizationId, b.OrganizationId);

        var cross = await GetOrganizationAsync(factory, a.AccessToken, b.OrganizationId);
        var crossBody = await cross.Content.ReadAsStringAsync();
        Assert.IsTrue(cross.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.Unauthorized,
            $"Cross-org response: {(int)cross.StatusCode} {crossBody}");
        var own = await GetOrganizationAsync(factory, a.AccessToken, a.OrganizationId);
        Assert.AreEqual(HttpStatusCode.OK, own.StatusCode);

        var logoutA = await SendLogoutAsync(factory, a, a.Csrf.RequestToken);
        Assert.AreEqual(HttpStatusCode.NoContent, logoutA.StatusCode);
        Assert.AreEqual(HttpStatusCode.OK,
            (await SendRefreshAsync(factory, b, b.Csrf.RequestToken)).StatusCode);
    }

    [TestMethod]
    public async Task RefreshCookie_RemainsBoundToItsOrganizationWhenHeaderDiffers()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var sessionA = await CreateSessionAsync(factory);
        var sessionB = await CreateSessionAsync(factory);

        var response = await SendRefreshAsync(factory, sessionA, sessionA.Csrf.RequestToken, sessionB.OrganizationId, sessionB.RefreshTokenId);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.AreEqual(sessionA.OrganizationId.ToString(), body.RootElement.GetProperty("organizationId").GetString());

        var replacement = ExtractCookie(response, "refresh_token");
        await using var db = await OpenDbAsync();
        var replacementHash = DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(replacement);
        var replacementToken = await db.RefreshTokens.SingleAsync(x => x.TokenHash == replacementHash);
        Assert.AreEqual(sessionA.OrganizationId, replacementToken.OrganizationId);
        var untouchedSession = await db.RefreshTokens.SingleAsync(x => x.Id == sessionB.RefreshTokenId);
        Assert.IsNull(untouchedSession.RevokedAtUtc);
        Assert.IsNull(untouchedSession.ReplacedByTokenId);
    }

    [TestMethod]
    public async Task LogoutWithPreRotationCookie_RevokesReplacementInSameFamily()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var session = await CreateSessionAsync(factory);
        var independentSession = await LoginSessionAsync(factory, session);
        var rotated = await SendRefreshAsync(factory, session, session.Csrf.RequestToken);
        Assert.AreEqual(HttpStatusCode.OK, rotated.StatusCode);
        var replacement = ExtractCookie(rotated, "refresh_token");

        var logout = await SendLogoutAsync(factory, session, session.Csrf.RequestToken);
        Assert.AreEqual(HttpStatusCode.NoContent, logout.StatusCode);
        var repeatedLogout = await SendLogoutAsync(factory, session, session.Csrf.RequestToken);
        Assert.AreEqual(HttpStatusCode.NoContent, repeatedLogout.StatusCode);

        Assert.AreEqual(HttpStatusCode.Unauthorized,
            (await SendRefreshAsync(factory, session with { RefreshCookie = replacement }, session.Csrf.RequestToken)).StatusCode);
        await using var db = await OpenDbAsync();
        var replacementHash = DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(replacement);
        Assert.IsNotNull((await db.RefreshTokens.SingleAsync(x => x.TokenHash == replacementHash)).RevokedAtUtc);
        var independentHash = DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(independentSession.RefreshCookie);
        Assert.IsNull((await db.RefreshTokens.SingleAsync(x => x.TokenHash == independentHash)).RevokedAtUtc);
    }

    [TestMethod]
    public async Task InactiveUserOrMembership_RejectsRefreshAndRevokesOnlyThatFamily()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var inactiveUserSession = await CreateSessionAsync(factory);
        await using (var db = await OpenDbAsync())
        {
            var user = await db.Users.SingleAsync(x => x.NormalizedEmail == inactiveUserSession.Email.ToUpperInvariant());
            user.SetActive(false);
            await db.SaveChangesAsync();
        }
        Assert.AreEqual(HttpStatusCode.Unauthorized,
            (await SendRefreshAsync(factory, inactiveUserSession, inactiveUserSession.Csrf.RequestToken)).StatusCode);

        var inactiveMembershipSession = await CreateSessionAsync(factory);
        await using (var db = await OpenDbAsync())
        {
            var membership = await db.OrganizationMemberships.SingleAsync(x =>
                x.OrganizationId == inactiveMembershipSession.OrganizationId);
            membership.SetActive(false);
            await db.SaveChangesAsync();
        }
        Assert.AreEqual(HttpStatusCode.Forbidden,
            (await SendRefreshAsync(factory, inactiveMembershipSession, inactiveMembershipSession.Csrf.RequestToken)).StatusCode);
        await AssertTokenRevokedAsync(inactiveUserSession.RefreshCookie);
        await AssertTokenRevokedAsync(inactiveMembershipSession.RefreshCookie);
    }

    [TestMethod]
    public async Task ExistingAccessToken_IsRejectedAfterUserDeactivation()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var session = await CreateSessionAsync(factory);
        await using (var db = await OpenDbAsync())
        {
            var user = await db.Users.SingleAsync(x => x.NormalizedEmail == session.Email.ToUpperInvariant());
            user.SetActive(false);
            await db.SaveChangesAsync();
        }

        await AssertProtectedEndpointsUnauthorizedAsync(factory, session.AccessToken);
        using (var response = await SendBearerRequestAsync(
            factory, HttpMethod.Post, "/api/v1/agents/enrollment-codes", session.AccessToken))
            Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);

        await using (var db = await OpenDbAsync())
            Assert.IsFalse(await db.EnrollmentCodes.AnyAsync(x => x.OrganizationId == session.OrganizationId));

        Assert.AreEqual(HttpStatusCode.Unauthorized,
            (await SendRefreshAsync(factory, session, session.Csrf.RequestToken)).StatusCode);
        await AssertTokenRevokedAsync(session.RefreshCookie);
    }

    [TestMethod]
    public async Task ExistingAccessToken_IsRejectedAfterMembershipDeactivation()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var session = await CreateSessionAsync(factory);
        await using (var db = await OpenDbAsync())
        {
            var membership = await db.OrganizationMemberships.SingleAsync(
                x => x.OrganizationId == session.OrganizationId);
            membership.SetActive(false);
            await db.SaveChangesAsync();
        }

        await AssertProtectedEndpointsUnauthorizedAsync(factory, session.AccessToken);
        using (var response = await SendBearerRequestAsync(
            factory, HttpMethod.Post, "/api/v1/agents/enrollment-codes", session.AccessToken))
            Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);

        await using (var db = await OpenDbAsync())
            Assert.IsFalse(await db.EnrollmentCodes.AnyAsync(x => x.OrganizationId == session.OrganizationId));

        Assert.AreEqual(HttpStatusCode.Forbidden,
            (await SendRefreshAsync(factory, session, session.Csrf.RequestToken)).StatusCode);
        await AssertTokenRevokedAsync(session.RefreshCookie);
    }

    [TestMethod]
    public async Task ExistingAccessToken_IsRejectedAfterOrganizationDeactivation()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var session = await CreateSessionAsync(factory);
        await using (var db = await OpenDbAsync())
        {
            var organization = await db.Organizations.SingleAsync(x => x.Id == session.OrganizationId);
            organization.SetActive(false);
            await db.SaveChangesAsync();
        }

        await AssertProtectedEndpointsUnauthorizedAsync(factory, session.AccessToken);
        using (var response = await SendBearerRequestAsync(
            factory, HttpMethod.Post, "/api/v1/agents/enrollment-codes", session.AccessToken))
            Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);

        await using (var db = await OpenDbAsync())
            Assert.IsFalse(await db.EnrollmentCodes.AnyAsync(x => x.OrganizationId == session.OrganizationId));

        Assert.AreEqual(HttpStatusCode.Forbidden,
            (await SendRefreshAsync(factory, session, session.Csrf.RequestToken)).StatusCode);
        await AssertTokenRevokedAsync(session.RefreshCookie);
    }

    [TestMethod]
    public async Task ExistingAccessAndRefreshTokens_RemainInvalidAfterUserReactivation()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var session = await CreateSessionAsync(factory);
        await using (var db = await OpenDbAsync())
        {
            var user = await db.Users.SingleAsync(x => x.NormalizedEmail == session.Email.ToUpperInvariant());
            user.SetActive(false);
            await db.SaveChangesAsync();
            user.SetActive(true);
            await db.SaveChangesAsync();
        }

        using (var response = await SendBearerRequestAsync(factory, HttpMethod.Get, "/api/v1/auth/me", session.AccessToken))
            Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized,
            (await SendRefreshAsync(factory, session, session.Csrf.RequestToken)).StatusCode);
        await AssertTokenRevokedAsync(session.RefreshCookie);

        var renewedSession = await LoginSessionAsync(factory, session);
        using var renewedResponse = await SendBearerRequestAsync(
            factory, HttpMethod.Get, "/api/v1/auth/me", renewedSession.AccessToken);
        Assert.AreEqual(HttpStatusCode.OK, renewedResponse.StatusCode);
    }

    [TestMethod]
    public async Task ExistingAccessAndRefreshTokens_RemainInvalidAfterMembershipReactivation()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var session = await CreateSessionAsync(factory);
        await using (var db = await OpenDbAsync())
        {
            var membership = await db.OrganizationMemberships.SingleAsync(
                x => x.OrganizationId == session.OrganizationId);
            membership.SetActive(false);
            await db.SaveChangesAsync();
            membership.SetActive(true);
            await db.SaveChangesAsync();
        }

        using (var response = await SendBearerRequestAsync(factory, HttpMethod.Get, "/api/v1/auth/me", session.AccessToken))
            Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized,
            (await SendRefreshAsync(factory, session, session.Csrf.RequestToken)).StatusCode);
        await AssertTokenRevokedAsync(session.RefreshCookie);

        var renewedSession = await LoginSessionAsync(factory, session);
        using var renewedResponse = await SendBearerRequestAsync(
            factory, HttpMethod.Get, "/api/v1/auth/me", renewedSession.AccessToken);
        Assert.AreEqual(HttpStatusCode.OK, renewedResponse.StatusCode);
    }

    [TestMethod]
    public async Task ExistingAccessAndRefreshTokens_RemainInvalidAfterOrganizationReactivation()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var session = await CreateSessionAsync(factory);
        await using (var db = await OpenDbAsync())
        {
            var organization = await db.Organizations.SingleAsync(x => x.Id == session.OrganizationId);
            organization.SetActive(false);
            await db.SaveChangesAsync();
            organization.SetActive(true);
            await db.SaveChangesAsync();
        }

        using (var response = await SendBearerRequestAsync(factory, HttpMethod.Get, "/api/v1/auth/me", session.AccessToken))
            Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.AreEqual(HttpStatusCode.Unauthorized,
            (await SendRefreshAsync(factory, session, session.Csrf.RequestToken)).StatusCode);
        await AssertTokenRevokedAsync(session.RefreshCookie);

        var renewedSession = await LoginSessionAsync(factory, session);
        using var renewedResponse = await SendBearerRequestAsync(
            factory, HttpMethod.Get, "/api/v1/auth/me", renewedSession.AccessToken);
        Assert.AreEqual(HttpStatusCode.OK, renewedResponse.StatusCode);
    }

    [TestMethod]
    public async Task ExistingAccessToken_ValidatesHeaderSelectedOrganizationState()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var session = await CreateSessionAsync(factory);
        var selectedOrganizationId = await CreateOrganizationForUserAsync(session.Email, addMembership: true);

        try
        {
            using (var response = await SendBearerRequestAsync(
                factory, HttpMethod.Get, "/api/v1/documents", session.AccessToken, selectedOrganizationId.ToString()))
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

            await using (var db = await OpenDbAsync())
            {
                var organization = await db.Organizations.SingleAsync(x => x.Id == selectedOrganizationId);
                organization.SetActive(false);
                await db.SaveChangesAsync();
            }

            await AssertProtectedEndpointsUnauthorizedAsync(
                factory, session.AccessToken, selectedOrganizationId.ToString());
            using (var response = await SendBearerRequestAsync(
                factory, HttpMethod.Post, "/api/v1/agents/enrollment-codes",
                session.AccessToken, selectedOrganizationId.ToString()))
                Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);

            await using (var db = await OpenDbAsync())
                Assert.IsFalse(await db.EnrollmentCodes.AnyAsync(x => x.OrganizationId == selectedOrganizationId));

            using (var response = await SendBearerRequestAsync(
                factory, HttpMethod.Get, "/api/v1/documents", session.AccessToken))
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        }
        finally
        {
            await DeleteOrganizationAsync(selectedOrganizationId);
        }
    }

    [TestMethod]
    public async Task BearerValidation_RejectsInvalidOrUnlinkedOrganizationHeadersAndClaims()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var session = await CreateSessionAsync(factory);
        var unlinkedOrganizationId = await CreateOrganizationForUserAsync(session.Email, addMembership: false);

        try
        {
            using (var response = await SendBearerRequestAsync(
                factory, HttpMethod.Get, "/api/v1/documents", session.AccessToken, "invalid"))
                Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);

            using (var response = await SendBearerRequestAsync(
                factory, HttpMethod.Get, "/api/v1/documents",
                session.AccessToken, unlinkedOrganizationId.ToString()))
                Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);

            using (var response = await SendBearerRequestAsync(
                factory, HttpMethod.Get, "/api/v1/documents", session.AccessToken))
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);

            Guid userId;
            await using (var db = await OpenDbAsync())
                userId = (await db.Users.SingleAsync(x =>
                    x.NormalizedEmail == session.Email.ToUpperInvariant())).Id;

            foreach (var organizationClaim in new string?[] { null, "invalid" })
            {
                var token = CreateAccessToken(userId, organizationClaim);
                using var response = await SendBearerRequestAsync(
                    factory, HttpMethod.Get, "/api/v1/auth/me", token);
                Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
            }
        }
        finally
        {
            await DeleteOrganizationAsync(unlinkedOrganizationId);
        }
    }

    [TestMethod]
    public async Task BearerValidation_FailsClosedWhenDatabaseIsUnavailable()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var session = await CreateSessionAsync(factory);
        var unavailableConnectionString = new NpgsqlConnectionStringBuilder(ConnectionString())
        {
            Host = "127.0.0.1",
            Port = 1,
            Timeout = 1,
            CommandTimeout = 1,
            Pooling = false
        }.ConnectionString;

        var actionProbe = new ActionProbe();
        await using var unavailableFactory = new AuthenticationFactory(unavailableConnectionString)
            .WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            {
                services.Configure<MvcOptions>(options =>
                    options.Filters.Add(new ProbeActionFilter(actionProbe)));
            }));
        using var response = await SendBearerRequestAsync(
            unavailableFactory, HttpMethod.Get, "/api/v1/auth/me", session.AccessToken);
        Assert.AreEqual(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.IsFalse(actionProbe.ActionReached);
    }

    [TestMethod]
    public async Task AgentCredentials_RejectInactiveOrganizationAcrossPollingRoutes()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var organizationId = Guid.NewGuid();
        var agentId = Guid.NewGuid();
        var credential = DirectPrintCloud.Api.Security.CryptoHelper.RandomToken();
        await using (var db = await OpenDbAsync())
        {
            var organization = new DirectPrintCloud.Domain.Entities.Organization(
                organizationId, "Inactive Agent Org", $"agent-{Guid.NewGuid():N}");
            var agent = new DirectPrintCloud.Domain.Entities.Agent(
                agentId, organizationId, "HTTP Test Agent", $"machine-{Guid.NewGuid():N}",
                DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(credential));
            agent.Approve();
            organization.SetActive(false);
            db.Organizations.Add(organization);
            db.Agents.Add(agent);
            await db.SaveChangesAsync();
        }

        try
        {
            var requests = new (HttpMethod Method, string Path, object? Body)[]
            {
                (HttpMethod.Post, "/api/v1/agent/heartbeat", null),
                (HttpMethod.Post, "/api/v1/agent/jobs/claim", null),
                (HttpMethod.Post, $"/api/v1/agent/jobs/{Guid.NewGuid()}/renew", new { leaseId = Guid.NewGuid() }),
                (HttpMethod.Get, $"/api/v1/agent/jobs/{Guid.NewGuid()}/document", null),
                (HttpMethod.Post, $"/api/v1/agent/jobs/{Guid.NewGuid()}/events", new
                {
                    status = "DOWNLOADING",
                    correlationId = Guid.NewGuid().ToString("N")
                }),
                (HttpMethod.Post, $"/api/v1/agent/jobs/{Guid.NewGuid()}/complete", null)
            };

            var client = CreateClient(factory);
            foreach (var (method, path, body) in requests)
            {
                using var request = new HttpRequestMessage(method, path);
                request.Headers.TryAddWithoutValidation("X-Agent-Credential", credential);
                if (body is not null)
                    request.Content = JsonContent.Create(body);
                using var response = await client.SendAsync(request);
                Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode, path);
            }

            await using var verifyDb = await OpenDbAsync();
            Assert.IsNull((await verifyDb.Agents.SingleAsync(x => x.Id == agentId)).LastHeartbeatAtUtc);
        }
        finally
        {
            await using var db = await OpenDbAsync();
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM agents WHERE \"Id\" = {agentId}");
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM organizations WHERE \"Id\" = {organizationId}");
        }
    }

    [TestMethod]
    public async Task AgentApproval_RejectsReactivatingRevokedAgent()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var session = await CreateSessionAsync(factory);
        var agentId = Guid.NewGuid();
        await using (var db = await OpenDbAsync())
        {
            var agent = new DirectPrintCloud.Domain.Entities.Agent(
                agentId, session.OrganizationId, "Revoked Agent", $"machine-{Guid.NewGuid():N}", "credential-hash");
            agent.Revoke(DateTimeOffset.UtcNow);
            db.Agents.Add(agent);
            await db.SaveChangesAsync();
        }

        try
        {
            using var response = await SendBearerRequestAsync(
                factory, HttpMethod.Post, $"/api/v1/agents/{agentId}/approve",
                session.AccessToken, session.OrganizationId.ToString());
            Assert.AreEqual(HttpStatusCode.Conflict, response.StatusCode);

            await using var verifyDb = await OpenDbAsync();
            var persistedAgent = await verifyDb.Agents.SingleAsync(x => x.Id == agentId);
            Assert.IsFalse(persistedAgent.IsActive);
            Assert.AreEqual(DirectPrintCloud.Domain.Enums.ApprovalStatus.Revoked, persistedAgent.ApprovalStatus);
        }
        finally
        {
            await using var db = await OpenDbAsync();
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM agents WHERE \"Id\" = {agentId}");
        }
    }

    [TestMethod]
    public async Task EnrollmentCode_CannotEnrollAgentAfterOrganizationDeactivation()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var session = await CreateSessionAsync(factory);
        var machineIdentifier = $"machine-{Guid.NewGuid():N}";
        string? enrollmentCode = null;

        try
        {
            using (var codeResponse = await SendBearerRequestAsync(
                factory, HttpMethod.Post, "/api/v1/agents/enrollment-codes", session.AccessToken))
            {
                Assert.AreEqual(HttpStatusCode.OK, codeResponse.StatusCode);
                using var body = JsonDocument.Parse(await codeResponse.Content.ReadAsStringAsync());
                enrollmentCode = body.RootElement.GetProperty("code").GetString();
                Assert.IsFalse(string.IsNullOrWhiteSpace(enrollmentCode));
            }

            await using (var db = await OpenDbAsync())
            {
                var organization = await db.Organizations.SingleAsync(x => x.Id == session.OrganizationId);
                organization.SetActive(false);
                await db.SaveChangesAsync();
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/agents/enroll")
            {
                Content = JsonContent.Create(new
                {
                    code = enrollmentCode,
                    name = "HTTP Test Agent",
                    machineIdentifier
                })
            };
            using var client = CreateClient(factory);
            using var response = await client.SendAsync(request);
            Assert.AreEqual(HttpStatusCode.Forbidden, response.StatusCode);

            await using var verifyDb = await OpenDbAsync();
            var storedCode = await verifyDb.EnrollmentCodes.SingleAsync(x =>
                x.CodeHash == DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(enrollmentCode!));
            Assert.IsNull(storedCode.UsedAtUtc);
            Assert.IsFalse(await verifyDb.Agents.AnyAsync(x => x.MachineIdentifier == machineIdentifier));
        }
        finally
        {
            await using var db = await OpenDbAsync();
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM agents WHERE \"OrganizationId\" = {session.OrganizationId} AND \"MachineIdentifier\" = {machineIdentifier}");
        }
    }

    [TestMethod]
    public async Task DeactivationCutoffMigration_InvalidatesExistingRefreshCredentials()
    {
        var schema = "stage6b_cutoff_" + Guid.NewGuid().ToString("N");
        var tokenHash = DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(
            "pre-cutoff-refresh-" + Guid.NewGuid().ToString("N"));
        var organizationId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var schemaConnectionString = new NpgsqlConnectionStringBuilder(ConnectionString()) { SearchPath = schema }.ConnectionString;

        await using (var admin = new NpgsqlConnection(ConnectionString()))
        {
            await admin.OpenAsync();
            await using var createSchema = new NpgsqlCommand($"CREATE SCHEMA \"{schema}\"", admin);
            await createSchema.ExecuteNonQueryAsync();
        }

        try
        {
            var options = new DbContextOptionsBuilder<DirectPrintCloudDbContext>()
                .UseNpgsql(schemaConnectionString).Options;
            await using var db = new DirectPrintCloudDbContext(options);
            await db.Database.MigrateAsync("20261218100000_AddRefreshTokenFamily");
            await db.Database.ExecuteSqlInterpolatedAsync($"""
INSERT INTO organizations ("Id", "Name", "Slug", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
VALUES ({organizationId}, {"Cutoff Organization"}, {"cutoff-" + Guid.NewGuid().ToString("N")}, {true}, {now}, {now});
""");
            await db.Database.ExecuteSqlInterpolatedAsync($"""
INSERT INTO users ("Id", "Email", "NormalizedEmail", "PasswordHash", "DisplayName", "IsActive", "CreatedAtUtc", "UpdatedAtUtc")
VALUES ({userId}, {"cutoff@example.invalid"}, {"CUTOFF@EXAMPLE.INVALID"}, {"test-hash"}, {"Cutoff User"}, {true}, {now}, {now});
""");
            await db.Database.ExecuteSqlInterpolatedAsync($"""
INSERT INTO organization_memberships ("Id", "OrganizationId", "UserId", "Role", "IsActive", "CreatedAtUtc")
VALUES ({Guid.NewGuid()}, {organizationId}, {userId}, {0}, {true}, {now});
""");
            await db.Database.ExecuteSqlInterpolatedAsync($"""
INSERT INTO refresh_tokens ("Id", "UserId", "OrganizationId", "TokenHash", "CreatedAtUtc", "ExpiresAtUtc", "AbsoluteExpiresAtUtc", "RevokedAtUtc", "ReplacedByTokenId", "LastUsedAtUtc", "FamilyId")
VALUES ({Guid.NewGuid()}, {userId}, {organizationId}, {tokenHash}, {now}, {now.AddDays(1)}, {now.AddDays(1)}, {null}, {null}, {now}, {Guid.NewGuid()});
""");

            await db.Database.MigrateAsync();
            Assert.IsFalse(await db.RefreshTokens.AnyAsync(x => x.TokenHash == tokenHash));
        }
        finally
        {
            await using var admin = new NpgsqlConnection(ConnectionString());
            await admin.OpenAsync();
            await using var dropSchema = new NpgsqlCommand($"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE", admin);
            await dropSchema.ExecuteNonQueryAsync();
        }
    }

    [TestMethod]
    public async Task LegacySchemaUpgrade_InvalidatesPreOrganizationRefreshCredentials()
    {
        var schema = "stage6b_upgrade_" + Guid.NewGuid().ToString("N");
        var legacyCookie = "legacy-refresh-" + Guid.NewGuid().ToString("N");
        var tokenHash = DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(legacyCookie);
        var organizationId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var email = $"legacy-{Guid.NewGuid():N}@example.invalid";
        var now = DateTimeOffset.UtcNow;
        var schemaConnectionString = new NpgsqlConnectionStringBuilder(ConnectionString()) { SearchPath = schema }.ConnectionString;

        await using (var admin = new NpgsqlConnection(ConnectionString()))
        {
            await admin.OpenAsync();
            await using var createSchema = new NpgsqlCommand($"CREATE SCHEMA \"{schema}\"", admin);
            await createSchema.ExecuteNonQueryAsync();
        }

        try
        {
            var options = new DbContextOptionsBuilder<DirectPrintCloudDbContext>()
                .UseNpgsql(schemaConnectionString).Options;
            await using (var db = new DirectPrintCloudDbContext(options))
            {
                await db.Database.MigrateAsync("20261217000000_InitialDirectPrintCloudSchema");
                await db.Database.ExecuteSqlRawAsync("""ALTER TABLE refresh_tokens DROP COLUMN "OrganizationId";""");
                await db.Database.ExecuteSqlRawAsync("""ALTER TABLE refresh_tokens DROP COLUMN "LastUsedAtUtc";""");
                await db.Database.ExecuteSqlRawAsync("""ALTER TABLE refresh_tokens DROP COLUMN "AbsoluteExpiresAtUtc";""");
                await db.Database.ExecuteSqlInterpolatedAsync($"""
INSERT INTO organizations ("Id", "Name", "Slug", "CreatedAtUtc", "UpdatedAtUtc")
VALUES ({organizationId}, {"Legacy Organization"}, {"legacy-" + Guid.NewGuid().ToString("N")}, {now}, {now})
""");
                await db.Database.ExecuteSqlInterpolatedAsync($"""
INSERT INTO users ("Id", "Email", "NormalizedEmail", "PasswordHash", "DisplayName", "CreatedAtUtc", "UpdatedAtUtc")
VALUES ({userId}, {email}, {email.ToUpperInvariant()}, {"legacy-hash"}, {"Legacy User"}, {now}, {now})
""");
                await db.Database.ExecuteSqlInterpolatedAsync($"""
INSERT INTO refresh_tokens ("Id", "UserId", "TokenHash", "CreatedAtUtc", "ExpiresAtUtc")
VALUES ({Guid.NewGuid()}, {userId}, {tokenHash}, {now}, {now.AddDays(1)})
""");
                await db.Database.MigrateAsync();
                Assert.IsFalse(await db.RefreshTokens.AnyAsync(x => x.TokenHash == tokenHash));
            }

            await using var factory = new AuthenticationFactory(schemaConnectionString);
            var client = CreateClient(factory);
            var csrf = await GetCsrfAsync(client);
            var session = new SessionState(legacyCookie, string.Empty, csrf, string.Empty, organizationId, Guid.Empty, email, string.Empty);
            var response = await SendRefreshAsync(factory, session, csrf.RequestToken);
            Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        finally
        {
            await using var admin = new NpgsqlConnection(ConnectionString());
            await admin.OpenAsync();
            await using var dropSchema = new NpgsqlCommand($"DROP SCHEMA IF EXISTS \"{schema}\" CASCADE", admin);
            await dropSchema.ExecuteNonQueryAsync();
        }
    }

    [TestMethod]
    public async Task RefreshConcurrency_ExactlyOneSucceeds()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var session = await CreateSessionAsync(factory);

        var first = SendRefreshAsync(factory, session, session.Csrf.RequestToken);
        var second = SendRefreshAsync(factory, session, session.Csrf.RequestToken);
        var responses = await Task.WhenAll(first, second);

        Assert.AreEqual(1, responses.Count(x => x.StatusCode == HttpStatusCode.OK));
        Assert.AreEqual(1, responses.Count(x => x.StatusCode == HttpStatusCode.Unauthorized));
        var successfulResponse = responses.Single(x => x.StatusCode == HttpStatusCode.OK);
        var replacement = ExtractCookie(successfulResponse, "refresh_token");
        var oldHash = DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(session.RefreshCookie);
        var replacementHash = DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(replacement);
        await using (var db = await OpenDbAsync())
        {
            var oldToken = await db.RefreshTokens.SingleAsync(x => x.TokenHash == oldHash);
            Assert.IsNotNull(oldToken.RevokedAtUtc);
            Assert.IsTrue(oldToken.ReplacedByTokenId.HasValue);
            var family = await db.RefreshTokens.Where(x => x.FamilyId == oldToken.FamilyId).ToListAsync();
            Assert.AreEqual(2, family.Count);
            Assert.IsTrue(family.All(x => x.RevokedAtUtc.HasValue),
                "The losing reuse attempt must revoke the family created by the successful rotation.");
            Assert.AreEqual(oldToken.ReplacedByTokenId, family.Single(x => x.TokenHash == replacementHash).Id);
        }
        Assert.AreEqual(HttpStatusCode.Unauthorized,
            (await SendRefreshAsync(factory, session with { RefreshCookie = replacement }, session.Csrf.RequestToken)).StatusCode);
    }

    [TestMethod]
    public async Task ConcurrentLogoutAndRefresh_LeaveNoUsableFamilyCredential()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var session = await CreateSessionAsync(factory);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<HttpResponseMessage> RefreshAfterStartAsync()
        {
            await start.Task;
            return await SendRefreshAsync(factory, session, session.Csrf.RequestToken);
        }

        async Task<HttpResponseMessage> LogoutAfterStartAsync()
        {
            await start.Task;
            return await SendLogoutAsync(factory, session, session.Csrf.RequestToken);
        }

        var refreshTask = RefreshAfterStartAsync();
        var logoutTask = LogoutAfterStartAsync();
        start.SetResult();
        var refresh = await refreshTask;
        var logout = await logoutTask;

        Assert.IsTrue(refresh.StatusCode is HttpStatusCode.OK or HttpStatusCode.Unauthorized);
        Assert.AreEqual(HttpStatusCode.NoContent, logout.StatusCode);

        var oldHash = DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(session.RefreshCookie);
        string? replacement = refresh.StatusCode == HttpStatusCode.OK ? ExtractCookie(refresh, "refresh_token") : null;
        await using (var db = await OpenDbAsync())
        {
            var oldToken = await db.RefreshTokens.SingleAsync(x => x.TokenHash == oldHash);
            var family = await db.RefreshTokens.Where(x => x.FamilyId == oldToken.FamilyId).ToListAsync();
            Assert.IsTrue(family.All(x => x.RevokedAtUtc.HasValue));
        }

        if (replacement is not null)
            Assert.AreEqual(HttpStatusCode.Unauthorized,
                (await SendRefreshAsync(factory, session with { RefreshCookie = replacement }, session.Csrf.RequestToken)).StatusCode);
    }

    [TestMethod]
    public async Task CookieAndCsrfAttributes_AreSecure()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var session = await CreateSessionAsync(factory);
        StringAssert.Contains(session.RefreshSetCookie.ToLowerInvariant(), "httponly");
        StringAssert.Contains(session.RefreshSetCookie.ToLowerInvariant(), "secure");
        StringAssert.Contains(session.RefreshSetCookie.ToLowerInvariant(), "path=/api/v1/auth");
        StringAssert.Contains(session.RefreshSetCookie.ToLowerInvariant(), "samesite=strict");
        Assert.IsFalse(session.RefreshSetCookie.Contains("domain=", StringComparison.OrdinalIgnoreCase));

        var logout = await SendLogoutAsync(factory, session, session.Csrf.RequestToken);
        Assert.AreEqual(HttpStatusCode.NoContent, logout.StatusCode);
        var clearedCookie = ExtractCookieHeader(logout, "refresh_token").ToLowerInvariant();
        StringAssert.Contains(clearedCookie, "httponly");
        StringAssert.Contains(clearedCookie, "secure");
        StringAssert.Contains(clearedCookie, "path=/api/v1/auth");
        StringAssert.Contains(clearedCookie, "samesite=strict");
        StringAssert.Contains(clearedCookie, "expires=");
        StringAssert.Contains(clearedCookie, "1970");
    }

    [TestMethod]
    [DoNotParallelize]
    public async Task NonDevelopmentCookies_AreSecureForHttpRequests()
    {
        const string connectionStringVariable = "ConnectionStrings__DirectPrintCloud";
        const string signingKeyVariable = "Jwt__SigningKey";
        const string forwardedProxyVariable = "ForwardedHeaders__KnownProxies__0";
        var previousConnectionString = Environment.GetEnvironmentVariable(connectionStringVariable);
        var previousSigningKey = Environment.GetEnvironmentVariable(signingKeyVariable);
        var previousForwardedProxy = Environment.GetEnvironmentVariable(forwardedProxyVariable);
        try
        {
            Environment.SetEnvironmentVariable(connectionStringVariable, ConnectionString());
            Environment.SetEnvironmentVariable(signingKeyVariable, "stage6b-http-test-signing-key-32bytes-minimum");
            Environment.SetEnvironmentVariable(forwardedProxyVariable, "127.0.0.1");

            await using var factory = new AuthenticationFactory(ConnectionString(), "Production");
            var session = await CreateSessionAsync(factory, useHttps: false, forwardedHttps: true);

            StringAssert.Contains(session.RefreshSetCookie.ToLowerInvariant(), "secure");
            StringAssert.Contains(session.Csrf.SetCookie.ToLowerInvariant(), "secure");
        }
        finally
        {
            Environment.SetEnvironmentVariable(connectionStringVariable, previousConnectionString);
            Environment.SetEnvironmentVariable(signingKeyVariable, previousSigningKey);
            Environment.SetEnvironmentVariable(forwardedProxyVariable, previousForwardedProxy);
        }
    }

    private static async Task<SessionState> CreateSessionAsync(
        WebApplicationFactory<Program> factory, bool useHttps = true, bool forwardedHttps = false)
    {
        await EnsureDatabaseMigratedAsync();

        var client = CreateClient(factory, useHttps);
        if (forwardedHttps)
            client.DefaultRequestHeaders.TryAddWithoutValidation("X-Forwarded-Proto", "https");
        var csrf = await GetCsrfAsync(client);

        var unique = Guid.NewGuid().ToString("N");
        var email = $"http-{unique}@example.invalid";
        const string password = "Stage6BPass1";
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/register")
        {
            Content = JsonContent.Create(new
            {
                email,
                password,
                displayName = "HTTP Test",
                organizationName = $"HTTP Org {unique}"
            })
        };
        request.Headers.TryAddWithoutValidation("Cookie", csrf.Cookie);
        request.Headers.TryAddWithoutValidation(csrf.HeaderName, csrf.RequestToken);
        var register = await client.SendAsync(request);
        if (register.StatusCode != HttpStatusCode.OK)
            throw new InvalidOperationException($"Registration failed: {(int)register.StatusCode}");

        var refreshSetCookie = register.Headers.GetValues("Set-Cookie")
            .Single(x => x.StartsWith("refresh_token=", StringComparison.Ordinal));
        var refreshCookie = refreshSetCookie.Split('=', 2)[1].Split(';', 2)[0];
        await AssertRefreshCredentialNotInJsonAsync(register);
        var auth = await register.Content.ReadFromJsonAsync<JsonElement>();
        var accessToken = auth.GetProperty("accessToken").GetString()!;
        var userId = auth.GetProperty("userId").GetGuid();
        var organizationId = auth.GetProperty("organizationId").GetGuid();
        CreatedTestAccounts.TryAdd(userId, organizationId);
        await using var db = await OpenDbAsync();
        var hash = DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(refreshCookie);
        var session = await db.RefreshTokens.SingleAsync(x => x.TokenHash == hash);
        return new SessionState(refreshCookie, refreshSetCookie, csrf, accessToken, session.OrganizationId, session.Id, email, password);
    }

    private static async Task<Guid> CreateOrganizationForUserAsync(string email, bool addMembership)
    {
        var organizationId = Guid.NewGuid();
        await using var db = await OpenDbAsync();
        var organization = new DirectPrintCloud.Domain.Entities.Organization(
            organizationId, "Additional HTTP Test Org", $"http-{Guid.NewGuid():N}");
        db.Organizations.Add(organization);
        if (addMembership)
        {
            var user = await db.Users.SingleAsync(x => x.NormalizedEmail == email.ToUpperInvariant());
            db.OrganizationMemberships.Add(new DirectPrintCloud.Domain.Entities.OrganizationMembership(
                Guid.NewGuid(), organizationId, user.Id, DirectPrintCloud.Domain.Enums.OrganizationRole.Owner));
        }
        await db.SaveChangesAsync();
        return organizationId;
    }

    private static async Task DeleteOrganizationAsync(Guid organizationId)
    {
        await using var db = await OpenDbAsync();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM organizations WHERE \"Id\" = {organizationId}");
    }

    private static string CreateAccessToken(Guid userId, string? organizationId)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId.ToString())
        };
        claims.Add(new Claim(
            "session_issued_at_utc_ticks",
            DateTimeOffset.UtcNow.UtcDateTime.Ticks.ToString(CultureInfo.InvariantCulture)));
        if (organizationId is not null)
            claims.Add(new Claim("organization_id", organizationId));

        var token = new JwtSecurityToken(
            issuer: "DirectPrintCloud",
            audience: "DirectPrintCloud.Api",
            claims: claims,
            notBefore: DateTime.UtcNow.AddSeconds(-1),
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestSigningKey)),
                SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static async Task<HttpResponseMessage> SendRefreshAsync(
        WebApplicationFactory<Program> factory, SessionState session, string? csrfToken,
        Guid? requestedOrganizationId = null, Guid? requestedRefreshTokenId = null)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false,
            BaseAddress = new Uri("https://localhost")
        });
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/refresh");
        request.Headers.TryAddWithoutValidation("Cookie",
            $"refresh_token={session.RefreshCookie}; {session.Csrf.Cookie}");
        if (csrfToken is not null)
            request.Headers.TryAddWithoutValidation(session.Csrf.HeaderName, csrfToken);
        if (requestedOrganizationId.HasValue)
            request.Headers.TryAddWithoutValidation("X-Organization-Id", requestedOrganizationId.Value.ToString());
        if (requestedRefreshTokenId.HasValue)
            request.Headers.TryAddWithoutValidation("X-Refresh-Session-Id", requestedRefreshTokenId.Value.ToString());
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> SendLogoutAsync(
        WebApplicationFactory<Program> factory, SessionState session, string? csrfToken)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false,
            BaseAddress = new Uri("https://localhost")
        });
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout");
        request.Headers.TryAddWithoutValidation("Cookie",
            $"refresh_token={session.RefreshCookie}; {session.Csrf.Cookie}");
        if (csrfToken is not null)
            request.Headers.TryAddWithoutValidation(session.Csrf.HeaderName, csrfToken);
        return await client.SendAsync(request);
    }

    private static async Task<SessionState> LoginSessionAsync(WebApplicationFactory<Program> factory, SessionState session)
    {
        var client = CreateClient(factory);
        var csrf = await GetCsrfAsync(client);
        var response = await SendLoginAsync(client, session, csrf, csrf.RequestToken);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        await AssertRefreshCredentialNotInJsonAsync(response);
        var refreshCookie = ExtractCookie(response, "refresh_token");
        var access = await response.Content.ReadFromJsonAsync<JsonElement>();
        await using var db = await OpenDbAsync();
        var hash = DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(refreshCookie);
        var token = await db.RefreshTokens.SingleAsync(x => x.TokenHash == hash);
        return new SessionState(refreshCookie, ExtractCookieHeader(response, "refresh_token"), csrf,
            access.GetProperty("accessToken").GetString()!, token.OrganizationId, token.Id, session.Email, session.Password);
    }

    private static async Task<HttpResponseMessage> SendLoginAsync(
        HttpClient client, SessionState session, CsrfInfo csrf, string? csrfToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login")
        {
            Content = JsonContent.Create(new { email = session.Email, password = session.Password })
        };
        request.Headers.TryAddWithoutValidation("Cookie", csrf.Cookie);
        if (csrfToken is not null)
            request.Headers.TryAddWithoutValidation(csrf.HeaderName, csrfToken);
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> SendRegisterAsync(
        HttpClient client, CsrfInfo csrf, object body, string? csrfToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/register")
        {
            Content = JsonContent.Create(body)
        };
        request.Headers.TryAddWithoutValidation("Cookie", csrf.Cookie);
        if (csrfToken is not null)
            request.Headers.TryAddWithoutValidation(csrf.HeaderName, csrfToken);
        return await client.SendAsync(request);
    }

    private static async Task<CsrfInfo> GetCsrfAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/v1/auth/csrf");
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        return new CsrfInfo(
            json.GetProperty("headerName").GetString()!,
            json.GetProperty("requestToken").GetString()!,
            ExtractCookiePair(response, ".AspNetCore.Antiforgery"),
            response.Headers.GetValues("Set-Cookie")
                .Single(x => x.Contains(".AspNetCore.Antiforgery", StringComparison.OrdinalIgnoreCase)));
    }

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory, bool useHttps = true)
    {
        return factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false,
            BaseAddress = new Uri(useHttps ? "https://localhost" : "http://localhost")
        });
    }

    private static string ExtractCookieHeader(HttpResponseMessage response, string name)
    {
        return response.Headers.GetValues("Set-Cookie")
            .Single(x => x.StartsWith($"{name}=", StringComparison.Ordinal));
    }

    private static async Task AssertRefreshCredentialNotInJsonAsync(HttpResponseMessage response)
    {
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.IsFalse(body.RootElement.TryGetProperty("refreshToken", out _));
        Assert.IsFalse(body.RootElement.TryGetProperty("refresh_token", out _));
    }

    private static async Task AssertSessionUnchangedAsync(SessionState session)
    {
        await using var db = await OpenDbAsync();
        var hash = DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(session.RefreshCookie);
        var token = await db.RefreshTokens.SingleAsync(x => x.TokenHash == hash);
        Assert.IsNull(token.RevokedAtUtc);
        Assert.IsFalse(token.ReplacedByTokenId.HasValue);
    }

    private static async Task AssertTokenRevokedAsync(string refreshCookie)
    {
        await using var db = await OpenDbAsync();
        var hash = DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(refreshCookie);
        Assert.IsNotNull((await db.RefreshTokens.SingleAsync(x => x.TokenHash == hash)).RevokedAtUtc);
    }

    private static async Task<HttpResponseMessage> GetOrganizationAsync(
        WebApplicationFactory<Program> factory, string accessToken, Guid organizationId)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false,
            BaseAddress = new Uri("https://localhost")
        });
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/organizations/current");
        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {accessToken}");
        request.Headers.TryAddWithoutValidation("X-Organization-Id", organizationId.ToString());
        return await client.SendAsync(request);
    }

    private static async Task AssertProtectedEndpointsUnauthorizedAsync(
        WebApplicationFactory<Program> factory, string accessToken, string? organizationHeader = null)
    {
        foreach (var path in new[]
        {
            "/api/v1/auth/me",
            "/api/v1/organizations/current",
            "/api/v1/printers",
            "/api/v1/agents",
            "/api/v1/documents",
            "/api/v1/print-jobs"
        })
        {
            using var response = await SendBearerRequestAsync(
                factory, HttpMethod.Get, path, accessToken, organizationHeader);
            Assert.AreEqual(HttpStatusCode.Unauthorized, response.StatusCode, path);
        }
    }

    private static async Task<HttpResponseMessage> SendBearerRequestAsync(
        WebApplicationFactory<Program> factory, HttpMethod method, string path, string accessToken,
        string? organizationHeader = null)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false,
            BaseAddress = new Uri("https://localhost")
        });
        var request = new HttpRequestMessage(method, path);
        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {accessToken}");
        if (organizationHeader is not null)
            request.Headers.TryAddWithoutValidation("X-Organization-Id", organizationHeader);
        return await client.SendAsync(request);
    }

    private static string ExtractCookie(HttpResponseMessage response, string name)
    {
        var cookie = response.Headers.GetValues("Set-Cookie")
            .Single(x => x.StartsWith($"{name}=", StringComparison.Ordinal));
        return cookie.Split('=', 2)[1].Split(';', 2)[0];
    }

    private static string ExtractCookiePair(HttpResponseMessage response, string name)
    {
        var cookie = response.Headers.GetValues("Set-Cookie")
            .Single(x => x.Contains(name, StringComparison.OrdinalIgnoreCase));
        return cookie.Split(';', 2)[0];
    }

    private static async Task<DirectPrintCloudDbContext> OpenDbAsync()
    {
        var options = new DbContextOptionsBuilder<DirectPrintCloudDbContext>()
            .UseNpgsql(ConnectionString()).Options;
        var db = new DirectPrintCloudDbContext(options);
        await db.Database.MigrateAsync();
        return db;
    }

    private static async Task EnsureDatabaseMigratedAsync()
    {
        await using var db = await OpenDbAsync();
    }

    private sealed record SessionState(string RefreshCookie, string RefreshSetCookie, CsrfInfo Csrf, string AccessToken,
        Guid OrganizationId, Guid RefreshTokenId, string Email, string Password);
    private sealed record CsrfInfo(string HeaderName, string RequestToken, string Cookie, string SetCookie);

    private sealed class ActionProbe
    {
        public bool ActionReached { get; set; }
    }

    private sealed class ProbeActionFilter(ActionProbe probe) : IAsyncActionFilter
    {
        public Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
        {
            probe.ActionReached = true;
            context.Result = new OkResult();
            return Task.CompletedTask;
        }
    }

    private sealed class AuthenticationFactory : WebApplicationFactory<Program>
    {
        private readonly string connectionString;
        private readonly string environmentName;

        public AuthenticationFactory(string connectionString, string environmentName = "Development")
        {
            this.connectionString = connectionString;
            this.environmentName = environmentName;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(environmentName);
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                configuration.Sources.Clear();
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DirectPrintCloud"] = connectionString,
                    ["Jwt:SigningKey"] = TestSigningKey,
                    ["Jwt:Issuer"] = "DirectPrintCloud",
                    ["Jwt:Audience"] = "DirectPrintCloud.Api"
                });
            });
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DirectPrintCloudDbContext>();
                services.RemoveAll<DbContextOptions<DirectPrintCloudDbContext>>();
                services.AddDbContext<DirectPrintCloudDbContext>(
                    options => options.UseNpgsql(connectionString));
                services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    options.RequireHttpsMetadata = false;
                    options.TokenValidationParameters = new TokenValidationParameters
                    {
                        ValidateIssuer = true,
                        ValidIssuer = "DirectPrintCloud",
                        ValidateAudience = true,
                        ValidAudience = "DirectPrintCloud.Api",
                        ValidateIssuerSigningKey = true,
                        IssuerSigningKey = new SymmetricSecurityKey(
                            Encoding.UTF8.GetBytes(TestSigningKey)),
                        ValidateLifetime = true,
                        ClockSkew = TimeSpan.Zero,
                        ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 }
                    };
                });
            });
        }
    }
}
