using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DirectPrintCloud.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DirectPrintCloud.IntegrationTests;

[TestClass]
public sealed class AuthenticationHttpTests
{
    private static string ConnectionString()
    {
        var value = Environment.GetEnvironmentVariable("ConnectionStrings__TestDatabase");
        if (string.IsNullOrWhiteSpace(value))
            throw new InvalidOperationException("ConnectionStrings__TestDatabase is required.");
        return value;
    }

    [TestMethod]
    public async Task CsrfRefreshAndLogout_AllRequiredCases()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var session = await CreateSessionAsync(factory);

        Assert.AreEqual(HttpStatusCode.BadRequest,
            (await SendRefreshAsync(factory, session, null)).StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest,
            (await SendRefreshAsync(factory, session, "invalid")).StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest,
            (await SendLogoutAsync(factory, session, null)).StatusCode);
        Assert.AreEqual(HttpStatusCode.BadRequest,
            (await SendLogoutAsync(factory, session, "invalid")).StatusCode);
        Assert.AreEqual(HttpStatusCode.OK,
            (await SendRefreshAsync(factory, session, session.Csrf.RequestToken)).StatusCode);

        var validLogout = await SendLogoutAsync(factory, session, session.Csrf.RequestToken);
        Assert.IsTrue(validLogout.StatusCode is HttpStatusCode.OK or HttpStatusCode.NoContent);
    }

    [TestMethod]
    public async Task RefreshReuse_OldCookieRejectedAndFamilyRevoked()
    {
        await using var factory = new AuthenticationFactory(ConnectionString());
        var session = await CreateSessionAsync(factory);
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
        Assert.IsTrue(logoutA.StatusCode is HttpStatusCode.OK or HttpStatusCode.NoContent);
        Assert.AreEqual(HttpStatusCode.OK,
            (await SendRefreshAsync(factory, b, b.Csrf.RequestToken)).StatusCode);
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

        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false,
            BaseAddress = new Uri(useHttps ? "https://localhost" : "http://localhost")
        });
        if (forwardedHttps)
            client.DefaultRequestHeaders.TryAddWithoutValidation("X-Forwarded-Proto", "https");
        var csrfResponse = await client.GetAsync("/api/v1/auth/csrf");
        csrfResponse.EnsureSuccessStatusCode();
        var json = await csrfResponse.Content.ReadFromJsonAsync<JsonElement>();
        var csrf = new CsrfInfo(
            json.GetProperty("headerName").GetString()!,
            json.GetProperty("requestToken").GetString()!,
            ExtractCookiePair(csrfResponse, ".AspNetCore.Antiforgery"),
            csrfResponse.Headers.GetValues("Set-Cookie")
                .Single(x => x.Contains(".AspNetCore.Antiforgery", StringComparison.OrdinalIgnoreCase)));

        var unique = Guid.NewGuid().ToString("N");
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/register")
        {
            Content = JsonContent.Create(new
            {
                email = $"http-{unique}@example.invalid",
                password = "Stage6BPass1",
                displayName = "HTTP Test",
                organizationName = $"HTTP Org {unique}"
            })
        };
        request.Headers.TryAddWithoutValidation("Cookie", csrf.Cookie);
        var register = await client.SendAsync(request);
        if (register.StatusCode != HttpStatusCode.OK)
            throw new InvalidOperationException($"Registration failed: {(int)register.StatusCode}");

        var refreshSetCookie = register.Headers.GetValues("Set-Cookie")
            .Single(x => x.StartsWith("refresh_token=", StringComparison.Ordinal));
        var refreshCookie = refreshSetCookie.Split('=', 2)[1].Split(';', 2)[0];
        var auth = await register.Content.ReadFromJsonAsync<JsonElement>();
        var accessToken = auth.GetProperty("accessToken").GetString()!;
        await using var db = await OpenDbAsync();
        var hash = DirectPrintCloud.Api.Security.CryptoHelper.Sha256Hex(refreshCookie);
        var session = await db.RefreshTokens.SingleAsync(x => x.TokenHash == hash);
        return new SessionState(refreshCookie, refreshSetCookie, csrf, accessToken, session.OrganizationId);
    }

    private static async Task<HttpResponseMessage> SendRefreshAsync(
        WebApplicationFactory<Program> factory, SessionState session, string? csrfToken)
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

    private sealed record SessionState(string RefreshCookie, string RefreshSetCookie, CsrfInfo Csrf, string AccessToken, Guid OrganizationId);
    private sealed record CsrfInfo(string HeaderName, string RequestToken, string Cookie, string SetCookie);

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
                    ["Jwt:SigningKey"] = "stage6b-http-test-signing-key-32bytes-minimum",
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
                            Encoding.UTF8.GetBytes("stage6b-http-test-signing-key-32bytes-minimum")),
                        ValidateLifetime = true,
                        ClockSkew = TimeSpan.Zero,
                        ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 }
                    };
                });
            });
        }
    }
}
