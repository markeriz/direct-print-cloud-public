using System.Net;
using System.Security.Claims;
using System.Text;
using DirectPrintCloud.Infrastructure.Persistence;
using DirectPrintCloud.Api.Security;
using DirectPrintCloud.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddScoped<TokenService>();
builder.Services.AddHostedService<RetentionBackgroundService>();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddOpenApi();
builder.Services.AddProblemDetails();
builder.Services.AddAntiforgery(options =>
{
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
});

var forwardedHeadersKnownProxies = builder.Configuration.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [];
var knownProxies = new List<IPAddress>(forwardedHeadersKnownProxies.Length);
foreach (var proxyAddress in forwardedHeadersKnownProxies)
{
    if (!IPAddress.TryParse(proxyAddress, out var address))
        throw new InvalidOperationException("ForwardedHeaders:KnownProxies must contain IP address literals.");
    knownProxies.Add(address);
}

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
    foreach (var knownProxy in knownProxies)
        options.KnownProxies.Add(knownProxy);
});

var connectionString = builder.Configuration.GetConnectionString("DirectPrintCloud");
if (string.IsNullOrWhiteSpace(connectionString) && builder.Environment.IsProduction())
{
    throw new InvalidOperationException("ConnectionStrings:DirectPrintCloud is required in production.");
}
builder.Services.AddDbContext<DirectPrintCloudDbContext>(options =>
{
    options.UseNpgsql(connectionString ?? "Host=localhost;Database=directprintcloud;Username=postgres");
});

var jwtSigningKey = builder.Configuration["Jwt:SigningKey"];
if (builder.Environment.IsProduction() && string.IsNullOrWhiteSpace(jwtSigningKey))
{
    throw new InvalidOperationException("Jwt:SigningKey is required in production.");
}
jwtSigningKey ??= "development-only-key-change-in-production-change-this-value";
if (Encoding.UTF8.GetBytes(jwtSigningKey).Length < 32)
{
    throw new InvalidOperationException("Jwt:SigningKey must be at least 32 bytes.");
}

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.RequireHttpsMetadata = builder.Environment.IsProduction();
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidateAudience = true,
            ValidAudience = builder.Configuration["Jwt:Audience"],
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSigningKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1),
            ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 }
        };
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var userValue = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier)
                    ?? context.Principal?.FindFirstValue("sub");
                var organizationValue = context.Principal?.FindFirstValue("organization_id");
                if (!Guid.TryParse(userValue, out var userId)
                    || !Guid.TryParse(organizationValue, out var organizationId))
                {
                    context.Fail("The access token is not bound to an active organization membership.");
                    return;
                }

                var db = context.HttpContext.RequestServices.GetRequiredService<DirectPrintCloudDbContext>();
                var hasActiveMembership = await db.OrganizationMemberships.AnyAsync(
                    x => x.UserId == userId
                        && x.OrganizationId == organizationId
                        && x.IsActive
                        && x.User.IsActive
                        && x.Organization.IsActive,
                    context.HttpContext.RequestAborted);
                if (!hasActiveMembership)
                    context.Fail("The access token is not bound to an active organization membership.");
            }
        };
    });

builder.Services.AddAuthorization();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddFixedWindowLimiter("auth", limiter =>
    {
        limiter.PermitLimit = 10;
        limiter.Window = TimeSpan.FromMinutes(1);
        limiter.QueueLimit = 0;
    });
});

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options =>
{
    options.AddPolicy("AdminCors", policy =>
    {
        policy.WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

builder.Services.AddHealthChecks();

var app = builder.Build();

app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseHttpsRedirection();
app.UseCors("AdminCors");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapControllers();
app.MapHealthEndpoints();

app.Run();

public partial class Program;
