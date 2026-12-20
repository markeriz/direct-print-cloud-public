using DirectPrintCloud.Api.Security;
using DirectPrintCloud.Api.Services;
using DirectPrintCloud.Contracts;
using DirectPrintCloud.Domain.Entities;
using DirectPrintCloud.Domain.Enums;
using DirectPrintCloud.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace DirectPrintCloud.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/agents")]
public sealed class AgentsController(DirectPrintCloudDbContext db, IOptions<AgentHeartbeatOptions> heartbeatOptions) : ControllerBase
{
    [HttpPost("enrollment-codes")]
    [EnableRateLimiting("agent-enrollment")]
    public async Task<IActionResult> CreateEnrollmentCode(CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(cancellationToken);
        if (context is null) return Forbid();
        var code = CryptoHelper.RandomToken(24);
        var enrollment = new EnrollmentCode(Guid.NewGuid(), context.OrganizationId, CryptoHelper.Sha256Hex(code), DateTimeOffset.UtcNow.AddMinutes(15));
        db.EnrollmentCodes.Add(enrollment);
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), context.OrganizationId, context.UserId, null, "agent.enrollment-code-created", "EnrollmentCode", enrollment.Id, HttpContext.TraceIdentifier, null));
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new CreateEnrollmentCodeResponse(enrollment.Id, code, enrollment.ExpiresAtUtc));
    }

    [AllowAnonymous]
    [HttpPost("enroll")]
    [EnableRateLimiting("agent-enrollment")]
    public async Task<IActionResult> Enroll([FromBody] AgentEnrollRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.Code) || request.Code.Length > 200 ||
            string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.MachineIdentifier))
            return ValidationProblem();
        var hash = CryptoHelper.Sha256Hex(request.Code);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var enrollment = await db.EnrollmentCodes
            .FromSqlInterpolated($"""SELECT * FROM enrollment_codes WHERE "CodeHash" = {hash} FOR UPDATE""")
            .Include(x => x.Organization)
            .FirstOrDefaultAsync(cancellationToken);
        if (enrollment is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Problem("Enrollment code is invalid.", statusCode: 400, title: "Invalid enrollment code");
        }
        if (!enrollment.Organization.IsActive)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Problem("The organization is inactive.", statusCode: 403, title: "Forbidden");
        }
        if (!enrollment.IsUsable(DateTimeOffset.UtcNow))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Problem("Enrollment code is expired or already used.", statusCode: 409, title: "Conflict");
        }
        if (await db.Agents.AnyAsync(x => x.OrganizationId == enrollment.OrganizationId && x.MachineIdentifier == request.MachineIdentifier.Trim(), cancellationToken))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Problem("Machine is already enrolled.", statusCode: 409, title: "Conflict");
        }

        var credential = CryptoHelper.RandomToken();
        var agent = new Agent(Guid.NewGuid(), enrollment.OrganizationId, request.Name, request.MachineIdentifier, CryptoHelper.Sha256Hex(credential));
        enrollment.MarkUsed(DateTimeOffset.UtcNow);
        db.Agents.Add(agent);
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), enrollment.OrganizationId, null, agent.Id, "agent.enrolled", "Agent", agent.Id, HttpContext.TraceIdentifier, null));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Ok(new AgentEnrollResponse(agent.Id, credential));
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken cancellationToken = default)
    {
        var context = await ResolveContextAsync(cancellationToken);
        if (context is null) return Forbid();
        page = Math.Clamp(page, 1, int.MaxValue); pageSize = Math.Clamp(pageSize, 1, 100);
        var now = DateTimeOffset.UtcNow;
        var agents = await db.Agents.Where(x => x.OrganizationId == context.OrganizationId)
            .OrderBy(x => x.Name).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new AgentResponse(
                x.Id, x.Name, x.MachineIdentifier, x.IsActive, x.ApprovalStatus.ToString(),
                x.CredentialVersion, x.LastHeartbeatAtUtc, x.AgentVersion,
                x.LastHeartbeatAtUtc.HasValue
                    && x.LastHeartbeatAtUtc <= now
                    && x.LastHeartbeatAtUtc >= now.AddSeconds(-heartbeatOptions.Value.OfflineThresholdSeconds)
                        ? "Online"
                        : x.LastHeartbeatAtUtc.HasValue ? "Offline" : "NeverSeen"))
            .ToListAsync(cancellationToken);
        return Ok(agents);
    }

    [HttpGet("{agentId:guid}")]
    public async Task<IActionResult> Get(Guid agentId, CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(cancellationToken);
        if (context is null) return Forbid();
        var agent = await db.Agents.SingleOrDefaultAsync(x => x.Id == agentId && x.OrganizationId == context.OrganizationId, cancellationToken);
        return agent is null ? NotFound() : Ok(CreateAgentResponse(agent, DateTimeOffset.UtcNow));
    }

    [HttpPost("{agentId:guid}/approve")]
    public async Task<IActionResult> Approve(Guid agentId, CancellationToken cancellationToken) => await MutateAgentAsync(agentId, "approved", a => a.Approve(), cancellationToken);

    [HttpPost("{agentId:guid}/reject")]
    public async Task<IActionResult> Reject(Guid agentId, CancellationToken cancellationToken) => await MutateAgentAsync(agentId, "rejected", a => { a.Reject(); return true; }, cancellationToken);

    [HttpPost("{agentId:guid}/revoke")]
    public async Task<IActionResult> Revoke(Guid agentId, CancellationToken cancellationToken) => await MutateAgentAsync(agentId, "revoked", a => { a.Revoke(DateTimeOffset.UtcNow); return true; }, cancellationToken);

    [HttpPost("{agentId:guid}/disable")]
    public async Task<IActionResult> Disable(Guid agentId, CancellationToken cancellationToken) => await MutateAgentAsync(agentId, "disabled", a => a.Disable(DateTimeOffset.UtcNow), cancellationToken);

    [HttpPost("{agentId:guid}/rotate-credentials")]
    public async Task<IActionResult> RotateCredential(Guid agentId, CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(cancellationToken);
        if (context is null) return Forbid();
        var agent = await db.Agents.SingleOrDefaultAsync(x => x.Id == agentId && x.OrganizationId == context.OrganizationId, cancellationToken);
        if (agent is null) return NotFound();
        var credential = CryptoHelper.RandomToken();
        agent.RotateCredential(CryptoHelper.Sha256Hex(credential), DateTimeOffset.UtcNow);
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), context.OrganizationId, context.UserId, agent.Id, "agent.credentials.rotated", "Agent", agent.Id, HttpContext.TraceIdentifier, null));
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new RotateAgentCredentialResponse(agent.Id, credential));
    }

    private async Task<IActionResult> MutateAgentAsync(Guid agentId, string action, Func<Agent, bool> mutate, CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(cancellationToken);
        if (context is null) return Forbid();
        var agent = await db.Agents.SingleOrDefaultAsync(x => x.Id == agentId && x.OrganizationId == context.OrganizationId, cancellationToken);
        if (agent is null) return NotFound();
        if (!mutate(agent))
            return Problem("A revoked Agent cannot be approved again.", statusCode: StatusCodes.Status409Conflict, title: "Conflict");
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), context.OrganizationId, context.UserId, agent.Id, $"agent.{action}", "Agent", agent.Id, HttpContext.TraceIdentifier, null));
        await db.SaveChangesAsync(cancellationToken);
        return Ok(CreateAgentResponse(agent, DateTimeOffset.UtcNow));
    }

    private AgentResponse CreateAgentResponse(Agent agent, DateTimeOffset now)
        => new(agent.Id, agent.Name, agent.MachineIdentifier, agent.IsActive, agent.ApprovalStatus.ToString(),
            agent.CredentialVersion, agent.LastHeartbeatAtUtc, agent.AgentVersion,
            heartbeatOptions.Value.GetStatus(agent.LastHeartbeatAtUtc, now));

    private async Task<OrganizationContextResult?> ResolveContextAsync(CancellationToken cancellationToken)
    {
        var userValue = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(userValue, out var userId)) return null;
        Guid organizationId;
        if (OrganizationContext.TryGetOrganizationId(Request, out var headerId)) organizationId = headerId;
        else if (!Guid.TryParse(User.FindFirstValue("organization_id"), out organizationId)) return null;
        var membership = await db.OrganizationMemberships.SingleOrDefaultAsync(x => x.OrganizationId == organizationId && x.UserId == userId && x.IsActive, cancellationToken);
        if (membership is null || membership.Role is not (OrganizationRole.Owner or OrganizationRole.Admin)) return null;
        return new OrganizationContextResult(organizationId, userId);
    }
}
