using System.Security.Claims;
using DirectPrintCloud.Api.Security;
using DirectPrintCloud.Contracts;
using DirectPrintCloud.Domain.Entities;
using DirectPrintCloud.Domain.Enums;
using DirectPrintCloud.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DirectPrintCloud.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/print-jobs")]
public sealed class PrintJobsController(DirectPrintCloudDbContext db) : ControllerBase
{
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreatePrintJobRequest request, CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(cancellationToken);
        if (context is null) return Forbid();
        if (request.Copies is < 1 or > 20 || string.IsNullOrWhiteSpace(request.IdempotencyKey) || request.IdempotencyKey.Length > 200)
            return ValidationProblem();
        var allowedPaper = new[] { "A4", "Letter" };
        var allowedOrientation = new[] { "Portrait", "Landscape" };
        var allowedColor = new[] { "Mono", "Color" };
        var allowedDuplex = new[] { "None", "LongEdge", "ShortEdge" };
        if (!allowedPaper.Contains(request.PaperSize) || !allowedOrientation.Contains(request.Orientation) ||
            !allowedColor.Contains(request.ColorMode) || !allowedDuplex.Contains(request.DuplexMode))
            return ValidationProblem();

        var existing = await db.PrintJobs.SingleOrDefaultAsync(x =>
            x.OrganizationId == context.OrganizationId && x.RequestedByUserId == context.UserId &&
            x.IdempotencyKey == request.IdempotencyKey.Trim(), cancellationToken);
        if (existing is not null) return Ok(ToResponse(existing));

        var document = await db.Documents.SingleOrDefaultAsync(x => x.Id == request.DocumentId &&
            x.OrganizationId == context.OrganizationId && x.ScanStatus == DocumentScanStatus.Accepted, cancellationToken);
        if (document is null) return Problem("Document was not found or accepted.", statusCode: 404, title: "Not found");
        var printer = await db.Printers.Include(x => x.Agent).SingleOrDefaultAsync(x => x.Id == request.PrinterId &&
            x.OrganizationId == context.OrganizationId && x.IsActive && x.ApprovalStatus == ApprovalStatus.AppApproved, cancellationToken);
        if (printer is null) return Problem("Printer was not found or is not approved.", statusCode: 404, title: "Not found");
        if (printer.AgentId is null || printer.Agent is null || !printer.Agent.IsActive || printer.Agent.ApprovalStatus != ApprovalStatus.AppApproved)
            return Problem("Printer has no eligible approved agent.", statusCode: 409, title: "Conflict");

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var job = new PrintJob(Guid.NewGuid(), context.OrganizationId, document.Id, printer.Id, context.UserId!.Value,
            request.IdempotencyKey.Trim(), request.Copies, request.PaperSize, request.Orientation, request.ColorMode,
            request.DuplexMode, request.Priority, now.AddHours(24));
        db.PrintJobs.Add(job);
        db.PrintJobEvents.Add(new PrintJobEvent(Guid.NewGuid(), job.Id, null, PrintJobStatus.Queued, "JobCreated", "User", context.UserId, HttpContext.TraceIdentifier, null));
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), context.OrganizationId, context.UserId, null, "print-job.created", "PrintJob", job.Id, HttpContext.TraceIdentifier, null));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Ok(ToResponse(job));
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken cancellationToken = default)
    {
        var context = await ResolveContextAsync(cancellationToken);
        if (context is null) return Forbid();
        page = Math.Clamp(page, 1, int.MaxValue); pageSize = Math.Clamp(pageSize, 1, 100);
        var jobs = await db.PrintJobs.Where(x => x.OrganizationId == context.OrganizationId)
            .OrderByDescending(x => x.CreatedAtUtc).Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(cancellationToken);
        return Ok(jobs.Select(ToResponse));
    }

    [HttpGet("{jobId:guid}")]
    public async Task<IActionResult> Get(Guid jobId, CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(cancellationToken);
        if (context is null) return Forbid();
        var job = await db.PrintJobs.SingleOrDefaultAsync(x => x.Id == jobId && x.OrganizationId == context.OrganizationId, cancellationToken);
        return job is null ? NotFound() : Ok(ToResponse(job));
    }

    [HttpPost("{jobId:guid}/cancel")]
    public async Task<IActionResult> Cancel(Guid jobId, CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(cancellationToken);
        if (context is null) return Forbid();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var job = await db.PrintJobs.FromSqlInterpolated($"""
            SELECT * FROM print_jobs
            WHERE "Id" = {jobId} AND "OrganizationId" = {context.OrganizationId}
            FOR UPDATE
            """).FirstOrDefaultAsync(cancellationToken);
        if (job is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return NotFound();
        }
        var previous = job.Status;
        if (!job.Cancel(DateTimeOffset.UtcNow))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict(new { code = "CANCEL_NOT_ALLOWED", message = "The job is already in submission or a terminal state." });
        }
        db.PrintJobEvents.Add(new PrintJobEvent(Guid.NewGuid(), job.Id, previous, job.Status, "JobCancelled", "User", context.UserId, HttpContext.TraceIdentifier, null));
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), context.OrganizationId, context.UserId, null, "print-job.cancelled", "PrintJob", job.Id, HttpContext.TraceIdentifier, null));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Ok(ToResponse(job));
    }

    [HttpGet("{jobId:guid}/events")]
    public async Task<IActionResult> Events(Guid jobId, CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(cancellationToken);
        if (context is null) return Forbid();
        var jobExists = await db.PrintJobs.AnyAsync(x => x.Id == jobId && x.OrganizationId == context.OrganizationId, cancellationToken);
        if (!jobExists) return NotFound();
        var events = await db.PrintJobEvents.Where(x => x.PrintJobId == jobId).OrderBy(x => x.CreatedAtUtc)
            .Select(x => new PrintJobEventResponse(x.Id, x.PreviousStatus.HasValue ? x.PreviousStatus.Value.ToString() : null, x.NewStatus.ToString(), x.EventType, x.ActorType, x.CorrelationId, x.CreatedAtUtc)).ToListAsync(cancellationToken);
        return Ok(events);
    }

    private static PrintJobResponse ToResponse(PrintJob job) => new(job.Id, job.OrganizationId, job.DocumentId, job.PrinterId, job.Status.ToString(), job.Copies, job.AttemptCount, job.CreatedAtUtc, job.ExpiresAtUtc);

    private async Task<OrganizationContextResult?> ResolveContextAsync(CancellationToken cancellationToken)
    {
        var value = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(value, out var userId)) return null;
        Guid organizationId;
        if (OrganizationContext.TryGetOrganizationId(Request, out var headerId)) organizationId = headerId;
        else if (!Guid.TryParse(User.FindFirstValue("organization_id"), out organizationId)) return null;
        var membership = await db.OrganizationMemberships.AnyAsync(x => x.OrganizationId == organizationId && x.UserId == userId && x.IsActive, cancellationToken);
        return membership ? new OrganizationContextResult(organizationId, userId) : null;
    }
}
