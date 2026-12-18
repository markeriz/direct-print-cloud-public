using DirectPrintCloud.Api.Security;
using DirectPrintCloud.Domain.Entities;
using DirectPrintCloud.Domain.Enums;
using DirectPrintCloud.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DirectPrintCloud.Api.Controllers;

[ApiController]
[Route("api/v1/agent")]
public sealed class AgentPollingController(DirectPrintCloudDbContext db, IConfiguration configuration) : ControllerBase
{
    [HttpPost("heartbeat")]
    public async Task<IActionResult> Heartbeat(CancellationToken cancellationToken)
    {
        var agent = await AuthenticateAgentAsync(cancellationToken);
        if (agent is null) return Unauthorized();
        agent.Heartbeat(DateTimeOffset.UtcNow);
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), agent.OrganizationId, null, agent.Id, "agent.heartbeat", "Agent", agent.Id, HttpContext.TraceIdentifier, null));
        await db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    [HttpPost("jobs/claim")]
    public async Task<IActionResult> Claim(CancellationToken cancellationToken)
    {
        var agent = await AuthenticateAgentAsync(cancellationToken);
        if (agent is null) return Unauthorized();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var job = await db.PrintJobs.FromSqlInterpolated($"""
            SELECT * FROM print_jobs
            WHERE "Status" = {(int)PrintJobStatus.Queued}
              AND "OrganizationId" = {agent.OrganizationId}
              AND printer_id IN (
                SELECT "Id" FROM printers
                WHERE "OrganizationId" = {agent.OrganizationId}
                  AND "AgentId" = {agent.Id}
                  AND "IsActive" = true
                  AND "ApprovalStatus" = {(int)ApprovalStatus.AppApproved}
              )
              AND "ExpiresAtUtc" > {DateTimeOffset.UtcNow}
            ORDER BY "Priority" DESC, "CreatedAtUtc"
            FOR UPDATE SKIP LOCKED
            LIMIT 1
            """).FirstOrDefaultAsync(cancellationToken);
        if (job is null) { await transaction.CommitAsync(cancellationToken); return Ok(new { jobs = Array.Empty<object>() }); }
        var leaseId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        if (!job.Claim(leaseId, agent.Id, now.AddMinutes(10), now))
            return Conflict();
        db.PrintJobEvents.Add(new PrintJobEvent(Guid.NewGuid(), job.Id, PrintJobStatus.Queued, PrintJobStatus.Claimed, "JobClaimed", "Agent", agent.Id, HttpContext.TraceIdentifier, null));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Ok(new
        {
            jobId = job.Id,
            leaseId,
            leaseExpiresAtUtc = job.LeaseExpiresAtUtc,
            documentId = job.DocumentId,
            printerId = job.PrinterId,
            copies = job.Copies,
            paperSize = job.PaperSize,
            orientation = job.Orientation,
            colorMode = job.ColorMode,
            duplexMode = job.DuplexMode
        });
    }

    [HttpPost("jobs/{jobId:guid}/renew")]
    public async Task<IActionResult> Renew(Guid jobId, [FromBody] RenewLeaseRequest request, CancellationToken cancellationToken)
    {
        var agent = await AuthenticateAgentAsync(cancellationToken);
        if (agent is null) return Unauthorized();
        var job = await db.PrintJobs.SingleOrDefaultAsync(x => x.Id == jobId && x.OrganizationId == agent.OrganizationId, cancellationToken);
        if (job is null) return NotFound();
        if (!job.RenewLease(request.LeaseId, agent.Id, DateTimeOffset.UtcNow.AddMinutes(10), DateTimeOffset.UtcNow))
            return Conflict();
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new { leaseExpiresAtUtc = job.LeaseExpiresAtUtc });
    }

    [HttpGet("jobs/{jobId:guid}/document")]
    public async Task<IActionResult> DownloadDocument(Guid jobId, [FromHeader(Name = "X-Lease-Id")] Guid? leaseId, CancellationToken cancellationToken)
    {
        var agent = await AuthenticateAgentAsync(cancellationToken);
        if (agent is null) return Unauthorized();
        var job = await db.PrintJobs.Include(x => x.Document).SingleOrDefaultAsync(x => x.Id == jobId && x.OrganizationId == agent.OrganizationId, cancellationToken);
        if (job is null || job.AssignedAgentId != agent.Id || job.LeaseId != leaseId || job.LeaseExpiresAtUtc <= DateTimeOffset.UtcNow)
            return Conflict();
        var root = configuration["DocumentStorage:RootPath"];
        if (string.IsNullOrWhiteSpace(root)) return Problem("Document storage is not configured.", statusCode: 500);
        var path = Path.GetFullPath(Path.Combine(root, job.Document.StorageKey));
        if (!System.IO.File.Exists(path)) return Problem("Document file is unavailable.", statusCode: 404);
        var stream = System.IO.File.OpenRead(path);
        return File(stream, "application/pdf", enableRangeProcessing: true);
    }

    [HttpPost("jobs/{jobId:guid}/events")]
    public async Task<IActionResult> ReportEvent(Guid jobId, [FromHeader(Name = "X-Lease-Id")] Guid? leaseId,
        [FromHeader(Name = "X-Correlation-Id")] string? correlationId, [FromBody] AgentEventRequest request, CancellationToken cancellationToken)
    {
        var agent = await AuthenticateAgentAsync(cancellationToken);
        if (agent is null) return Unauthorized();
        var job = await db.PrintJobs.SingleOrDefaultAsync(x => x.Id == jobId && x.OrganizationId == agent.OrganizationId, cancellationToken);
        if (job is null || job.AssignedAgentId != agent.Id || job.LeaseId != leaseId)
            return Conflict();
        if (!TryMapAgentStatus(request.Status, out var status))
            return ValidationProblem();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var cid = string.IsNullOrWhiteSpace(correlationId) ? request.CorrelationId : correlationId;
        if (string.IsNullOrWhiteSpace(cid)) return ValidationProblem();
        if (await db.PrintJobEvents.AnyAsync(x => x.PrintJobId == jobId && x.CorrelationId == cid, cancellationToken))
            return Ok();
        var previous = job.Status;
        if (!job.TransitionTo(status, DateTimeOffset.UtcNow))
            return Conflict(new { code = "INVALID_TRANSITION", message = "The reported transition is not allowed from the current state." });
        db.PrintJobEvents.Add(new PrintJobEvent(Guid.NewGuid(), job.Id, previous, status, request.Status, "Agent", agent.Id, cid, null));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return NoContent();
    }

    [HttpPost("jobs/{jobId:guid}/complete")]
    public async Task<IActionResult> Complete(Guid jobId, [FromHeader(Name = "X-Lease-Id")] Guid? leaseId,
        [FromHeader(Name = "X-Correlation-Id")] string? correlationId, CancellationToken cancellationToken)
    {
        var agent = await AuthenticateAgentAsync(cancellationToken);
        if (agent is null) return Unauthorized();
        var job = await db.PrintJobs.SingleOrDefaultAsync(x => x.Id == jobId && x.OrganizationId == agent.OrganizationId, cancellationToken);
        if (job is null || job.AssignedAgentId != agent.Id || job.LeaseId != leaseId)
            return Conflict();
        var cid = correlationId ?? $"complete-{jobId:N}";
        if (await db.PrintJobEvents.AnyAsync(x => x.PrintJobId == jobId && x.CorrelationId == cid, cancellationToken))
            return Ok();
        var previous = job.Status;
        if (!job.TransitionTo(PrintJobStatus.SpoolerCompleted, DateTimeOffset.UtcNow))
            return Conflict();
        db.PrintJobEvents.Add(new PrintJobEvent(Guid.NewGuid(), job.Id, previous, PrintJobStatus.SpoolerCompleted, "SpoolerCompleted", "Agent", agent.Id, cid, null));
        await db.SaveChangesAsync(cancellationToken);
        return NoContent();
    }

    private async Task<Agent?> AuthenticateAgentAsync(CancellationToken cancellationToken)
    {
        var credential = Request.Headers["X-Agent-Credential"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(credential)) return null;
        var hash = CryptoHelper.Sha256Hex(credential);
        var agent = await db.Agents.SingleOrDefaultAsync(
            x => x.CredentialHash == hash && x.Organization.IsActive,
            cancellationToken);
        if (agent is null || !agent.IsActive || agent.ApprovalStatus != ApprovalStatus.AppApproved) return null;
        return agent;
    }

    private static bool TryMapAgentStatus(string status, out PrintJobStatus state)
    {
        state = status.ToUpperInvariant() switch
        {
            "DOWNLOADING" => PrintJobStatus.Downloading,
            "PREPARED" => PrintJobStatus.Prepared,
            "SUBMITTING" => PrintJobStatus.Submitting,
            "SUBMITTED_TO_SPOOLER" => PrintJobStatus.SubmittedToSpooler,
            "SPOOLER_COMPLETED" => PrintJobStatus.SpoolerCompleted,
            "FAILED" => PrintJobStatus.Failed,
            "UNKNOWN" => PrintJobStatus.Unknown,
            _ => PrintJobStatus.Unknown
        };
        return status.Equals("DOWNLOADING", StringComparison.OrdinalIgnoreCase) ||
               status.Equals("PREPARED", StringComparison.OrdinalIgnoreCase) ||
               status.Equals("SUBMITTING", StringComparison.OrdinalIgnoreCase) ||
               status.Equals("SUBMITTED_TO_SPOOLER", StringComparison.OrdinalIgnoreCase) ||
               status.Equals("SPOOLER_COMPLETED", StringComparison.OrdinalIgnoreCase) ||
               status.Equals("FAILED", StringComparison.OrdinalIgnoreCase) ||
               status.Equals("UNKNOWN", StringComparison.OrdinalIgnoreCase);
    }
}

public sealed record RenewLeaseRequest(Guid LeaseId);
public sealed record AgentEventRequest(string Status, string? CorrelationId);
