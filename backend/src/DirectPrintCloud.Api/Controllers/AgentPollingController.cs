using DirectPrintCloud.Api.Security;
using DirectPrintCloud.Domain.Entities;
using DirectPrintCloud.Domain.Enums;
using DirectPrintCloud.Infrastructure.Persistence;
using DirectPrintCloud.Contracts;
using DirectPrintCloud.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using System.Text.Json;

namespace DirectPrintCloud.Api.Controllers;

[ApiController]
[Route("api/v1/agent")]
public sealed class AgentPollingController(
    DirectPrintCloudDbContext db,
    IConfiguration configuration,
    DocumentStorageService documentStorage,
    IOptions<AgentHeartbeatOptions> heartbeatOptions) : ControllerBase
{
    [HttpGet("identity")]
    [EnableRateLimiting("agent-auth")]
    public async Task<IActionResult> Identity(CancellationToken cancellationToken)
    {
        var agent = await AuthenticateAgentAsync(cancellationToken);
        if (agent is null) return AgentProblem(StatusCodes.Status401Unauthorized, "AGENT_UNAUTHORIZED", "Unauthorized");
        return Ok(new AgentIdentityResponse(
            agent.Id,
            agent.OrganizationId,
            agent.Name,
            agent.MachineIdentifier,
            agent.ApprovalStatus.ToString(),
            agent.IsActive,
            agent.CredentialVersion));
    }
    [HttpPost("credentials/rotate")]
    [EnableRateLimiting("agent-auth")]
    public async Task<IActionResult> RotateCredential(CancellationToken cancellationToken)
    {
        var agent = await AuthenticateAgentAsync(cancellationToken);
        if (agent is null) return AgentProblem(StatusCodes.Status401Unauthorized, "AGENT_UNAUTHORIZED", "Unauthorized");

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var persisted = await db.Agents
            .FromSqlInterpolated($"""SELECT * FROM agents WHERE "Id" = {agent.Id} FOR UPDATE""")
            .FirstOrDefaultAsync(cancellationToken);
        if (persisted is null || !persisted.IsActive ||
            persisted.ApprovalStatus != ApprovalStatus.AppApproved ||
            persisted.OrganizationId != agent.OrganizationId)
        {
            await transaction.RollbackAsync(cancellationToken);
            return AgentProblem(StatusCodes.Status401Unauthorized, "AGENT_UNAUTHORIZED", "Unauthorized");
        }

        var credential = CryptoHelper.RandomToken();
        persisted.RotateCredential(CryptoHelper.Sha256Hex(credential), DateTimeOffset.UtcNow);
        db.AuditEvents.Add(new AuditEvent(
            Guid.NewGuid(), persisted.OrganizationId, null, persisted.Id,
            "agent.credentials.self-rotated", "Agent", persisted.Id,
            HttpContext.TraceIdentifier, null));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Ok(new RotateAgentCredentialResponse(persisted.Id, credential));
    }

    [HttpPost("heartbeat")]
    [EnableRateLimiting("agent-auth")]
    public async Task<IActionResult> Heartbeat([FromBody] AgentHeartbeatRequest request, CancellationToken cancellationToken)
    {
        var agent = await AuthenticateAgentAsync(cancellationToken);
        if (agent is null) return AgentProblem(StatusCodes.Status401Unauthorized, "AGENT_UNAUTHORIZED", "Unauthorized");
        if (request.AgentVersion is { Length: > 100 })
            return ValidationProblem();
        var now = DateTimeOffset.UtcNow;
        agent.Heartbeat(now, request.AgentVersion);
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), agent.OrganizationId, null, agent.Id, "agent.heartbeat", "Agent", agent.Id, HttpContext.TraceIdentifier, null));
        await db.SaveChangesAsync(cancellationToken);
        return Ok(new AgentHeartbeatResponse(
            agent.Id,
            agent.OrganizationId,
            heartbeatOptions.Value.GetStatus(agent.LastHeartbeatAtUtc, now),
            agent.ApprovalStatus.ToString(),
            now,
            agent.LastHeartbeatAtUtc!.Value,
            heartbeatOptions.Value.ExpectedIntervalSeconds,
            heartbeatOptions.Value.OfflineThresholdSeconds));
    }

    [HttpPost("jobs/claim")]
    [EnableRateLimiting("agent-auth")]
    public async Task<IActionResult> Claim(CancellationToken cancellationToken)
    {
        var agent = await AuthenticateAgentAsync(cancellationToken);
        if (agent is null) return AgentProblem(StatusCodes.Status401Unauthorized, "AGENT_UNAUTHORIZED", "Unauthorized");
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var job = await db.PrintJobs.FromSqlInterpolated($"""
            SELECT * FROM print_jobs
            WHERE "Status" = {(int)PrintJobStatus.Queued}
              AND "OrganizationId" = {agent.OrganizationId}
              AND "PrinterId" IN (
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
        if (job is null)
        {
            await transaction.CommitAsync(cancellationToken);
            return Ok(new AgentJobClaimResponse(Array.Empty<AgentJobClaimedResponse>()));
        }
        var leaseId = Guid.NewGuid();
        var attemptId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        if (!job.Claim(leaseId, attemptId, agent.Id, now.AddMinutes(10), now))
        {
            await transaction.RollbackAsync(cancellationToken);
            return AgentProblem(StatusCodes.Status409Conflict, "CLAIM_CONFLICT", "Claim conflict");
        }
        db.PrintJobEvents.Add(new PrintJobEvent(
            Guid.NewGuid(), job.Id, PrintJobStatus.Queued, PrintJobStatus.Claimed, "JobClaimed",
            "Agent", agent.Id, HttpContext.TraceIdentifier, null, attemptId: attemptId));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Ok(new AgentJobClaimResponse(
        [
            new AgentJobClaimedResponse(
                job.Id, leaseId, attemptId, job.LeaseExpiresAtUtc!.Value,
                job.DocumentId, job.PrinterId, job.Copies, job.PaperSize,
                job.Orientation, job.ColorMode, job.DuplexMode)
        ]));
    }

    [HttpPost("jobs/{jobId:guid}/renew")]
    [EnableRateLimiting("agent-auth")]
    public async Task<IActionResult> Renew(Guid jobId, [FromBody] RenewLeaseRequest request, CancellationToken cancellationToken)
    {
        var agent = await AuthenticateAgentAsync(cancellationToken);
        if (agent is null) return AgentProblem(StatusCodes.Status401Unauthorized, "AGENT_UNAUTHORIZED", "Unauthorized");
        if (request.LeaseId == Guid.Empty || request.AttemptId == Guid.Empty)
            return ValidationProblem();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var job = await db.PrintJobs.FromSqlInterpolated($"""
            SELECT * FROM print_jobs
            WHERE "Id" = {jobId} AND "OrganizationId" = {agent.OrganizationId}
            FOR UPDATE
            """).FirstOrDefaultAsync(cancellationToken);
        if (job is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return AgentProblem(StatusCodes.Status404NotFound, "JOB_NOT_FOUND", "Job not found");
        }
        var now = DateTimeOffset.UtcNow;
        if (!job.HasValidAttemptLease(request.AttemptId, request.LeaseId, agent.Id, now)
            || !job.RenewLease(request.LeaseId, agent.Id, now.AddMinutes(10), now))
        {
            await transaction.RollbackAsync(cancellationToken);
            return AgentProblem(StatusCodes.Status409Conflict, "ATTEMPT_OR_LEASE_INVALID", "Lease conflict", "The attempt and lease are not active for this Agent or cannot be renewed in the current state.");
        }
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Ok(new RenewLeaseResponse(job.LeaseExpiresAtUtc!.Value));
    }

    [HttpGet("jobs/{jobId:guid}/document")]
    [EnableRateLimiting("agent-auth")]
    public async Task<IActionResult> DownloadDocument(
        Guid jobId,
        [FromHeader(Name = "X-Lease-Id")] Guid? leaseId,
        [FromHeader(Name = "X-Attempt-Id")] Guid? attemptId,
        CancellationToken cancellationToken)
    {
        var agent = await AuthenticateAgentAsync(cancellationToken);
        if (agent is null) return AgentProblem(StatusCodes.Status401Unauthorized, "AGENT_UNAUTHORIZED", "Unauthorized");
        if (!leaseId.HasValue || leaseId.Value == Guid.Empty
            || !attemptId.HasValue || attemptId.Value == Guid.Empty)
            return ValidationProblem();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var job = await db.PrintJobs.FromSqlInterpolated($"""
            SELECT * FROM print_jobs
            WHERE "Id" = {jobId} AND "OrganizationId" = {agent.OrganizationId}
            FOR UPDATE
            """).Include(x => x.Document).FirstOrDefaultAsync(cancellationToken);
        if (job is null || !job.HasValidAttemptLease(attemptId ?? Guid.Empty, leaseId ?? Guid.Empty, agent.Id, DateTimeOffset.UtcNow))
        {
            await transaction.RollbackAsync(cancellationToken);
            return AgentProblem(StatusCodes.Status409Conflict, "ATTEMPT_OR_LEASE_INVALID", "Lease conflict", "Document access requires a valid active attempt and lease.");
        }
        var root = configuration["DocumentStorage:RootPath"];
        if (string.IsNullOrWhiteSpace(root))
        {
            await transaction.RollbackAsync(cancellationToken);
            return AgentProblem(StatusCodes.Status500InternalServerError, "DOCUMENT_STORAGE_UNAVAILABLE", "Document storage unavailable");
        }
        var verifiedStream = await documentStorage.OpenVerifiedAsync(
            root, job.Document.StorageKey, job.Document.FileSizeBytes, job.Document.Sha256, cancellationToken);
        if (verifiedStream is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return AgentProblem(StatusCodes.Status409Conflict, "DOCUMENT_INTEGRITY_FAILURE", "Document integrity failure");
        }
        if (!job.HasValidAttemptLease(attemptId ?? Guid.Empty, leaseId ?? Guid.Empty, agent.Id, DateTimeOffset.UtcNow))
        {
            await verifiedStream.DisposeAsync();
            await transaction.RollbackAsync(cancellationToken);
            return AgentProblem(StatusCodes.Status409Conflict, "ATTEMPT_OR_LEASE_INVALID", "Lease conflict", "The attempt or lease expired before streaming began.");
        }
        await transaction.CommitAsync(cancellationToken);
        Response.Headers["X-Document-Sha256"] = job.Document.Sha256;
        Response.Headers["X-Document-Length"] = job.Document.FileSizeBytes.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Response.Headers["Content-Type"] = job.Document.ContentType;
        return File(verifiedStream, job.Document.ContentType, enableRangeProcessing: true);
    }

    [HttpPost("jobs/{jobId:guid}/events")]
    [EnableRateLimiting("agent-auth")]
    public async Task<IActionResult> ReportEvent(Guid jobId, [FromHeader(Name = "X-Lease-Id")] Guid? leaseId,
        [FromHeader(Name = "X-Correlation-Id")] string? correlationId, [FromBody] AgentEventRequest request, CancellationToken cancellationToken)
    {
        var agent = await AuthenticateAgentAsync(cancellationToken);
        if (agent is null) return AgentProblem(StatusCodes.Status401Unauthorized, "AGENT_UNAUTHORIZED", "Unauthorized");
        var eventType = request.Status?.Trim();
        if (request.AttemptId == Guid.Empty || !leaseId.HasValue || leaseId.Value == Guid.Empty
            || string.IsNullOrWhiteSpace(eventType) || eventType.Length > 50
            || !TryMapAgentStatus(eventType, out var status))
            return ValidationProblem();
        var cid = string.IsNullOrWhiteSpace(correlationId) ? request.CorrelationId : correlationId;
        if (string.IsNullOrWhiteSpace(cid) || cid.Length > 100)
            return ValidationProblem();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var job = await db.PrintJobs.FromSqlInterpolated($"""
            SELECT * FROM print_jobs
            WHERE "Id" = {jobId} AND "OrganizationId" = {agent.OrganizationId}
            FOR UPDATE
            """).FirstOrDefaultAsync(cancellationToken);
        if (job is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return AgentProblem(StatusCodes.Status404NotFound, "JOB_NOT_FOUND", "Job not found");
        }
        var now = DateTimeOffset.UtcNow;
        if (!job.OwnsAttemptLease(request.AttemptId, leaseId ?? Guid.Empty, agent.Id))
        {
            await transaction.RollbackAsync(cancellationToken);
            return AgentProblem(StatusCodes.Status409Conflict, "ATTEMPT_OR_LEASE_INVALID", "Attempt conflict", "The attempt and lease are not active for this Agent.");
        }
        var payloadHash = CryptoHelper.EventIdentitySha256(
            agent.OrganizationId, agent.Id, jobId,
            job.LeaseId ?? Guid.Empty, request.AttemptId, cid,
            eventType, eventType.ToUpperInvariant() + "|" + status.ToString().ToUpperInvariant());
        var existingEvent = await db.PrintJobEvents.SingleOrDefaultAsync(x =>
            x.PrintJobId == jobId && x.CorrelationId == cid, cancellationToken);
        if (existingEvent is not null)
        {
            var existingMatches = existingEvent.ActorId == agent.Id &&
                existingEvent.AttemptId == request.AttemptId &&
                existingEvent.NewStatus == status &&
                existingEvent.EventType.Equals(eventType, StringComparison.OrdinalIgnoreCase);
            if (!existingMatches)
            {
                await transaction.RollbackAsync(cancellationToken);
                return AgentProblem(StatusCodes.Status409Conflict, "IDEMPOTENCY_CONFLICT", "Idempotency conflict", "The correlation ID is already associated with a different event.");
            }
            if (existingEvent.CorrelationIdentityVersion is null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return AgentProblem(StatusCodes.Status409Conflict, "LEGACY_EVENT_NOT_VERIFIABLE", "Legacy event not verifiable", "This legacy correlation cannot be proven identical to the original payload.");
            }
            if (!string.Equals(existingEvent.CorrelationIdentityVersion, CryptoHelper.AgentEventIdentityVersion, StringComparison.Ordinal))
            {
                await transaction.RollbackAsync(cancellationToken);
                return AgentProblem(StatusCodes.Status409Conflict, "IDEMPOTENCY_VERSION_CONFLICT", "Idempotency version conflict", "The event identity version is not supported.");
            }
            if (existingEvent.CorrelationPayloadHash is null)
                existingEvent.SetCorrelationPayloadHash(payloadHash);
            else if (!string.Equals(existingEvent.CorrelationPayloadHash, payloadHash, StringComparison.Ordinal))
            {
                await transaction.RollbackAsync(cancellationToken);
                return AgentProblem(StatusCodes.Status409Conflict, "IDEMPOTENCY_CONFLICT", "Idempotency conflict", "The correlation payload conflicts with the original event.");
            }
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Ok();
        }
        if (!job.HasValidAttemptLease(request.AttemptId, leaseId ?? Guid.Empty, agent.Id, now))
        {
            await transaction.RollbackAsync(cancellationToken);
            return AgentProblem(StatusCodes.Status409Conflict, "ATTEMPT_OR_LEASE_INVALID", "Attempt conflict", "The attempt and lease are not active for this Agent.");
        }
        var previous = job.Status;
        if (!job.TransitionTo(status, now))
        {
            await transaction.RollbackAsync(cancellationToken);
            return AgentProblem(StatusCodes.Status409Conflict, "INVALID_TRANSITION", "Invalid transition", "The reported transition is not allowed from the current state.");
        }
        db.PrintJobEvents.Add(new PrintJobEvent(
            Guid.NewGuid(), job.Id, previous, status, eventType, "Agent", agent.Id, cid, null,
            payloadHash, CryptoHelper.AgentEventIdentityVersion, request.AttemptId));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return NoContent();
    }

    [HttpPost("jobs/{jobId:guid}/complete")]
    [EnableRateLimiting("agent-auth")]
    public async Task<IActionResult> Complete(
        Guid jobId,
        [FromHeader(Name = "X-Lease-Id")] Guid? leaseId,
        [FromHeader(Name = "X-Correlation-Id")] string? correlationId,
        [FromBody] AgentCompletionRequest request,
        CancellationToken cancellationToken)
    {
        var agent = await AuthenticateAgentAsync(cancellationToken);
        if (agent is null) return AgentProblem(StatusCodes.Status401Unauthorized, "AGENT_UNAUTHORIZED", "Unauthorized");
        if (request.AttemptId == Guid.Empty || !leaseId.HasValue || leaseId.Value == Guid.Empty)
            return ValidationProblem();
        var cid = correlationId ?? $"complete-{jobId:N}";
        if (cid.Length > 100)
            return ValidationProblem();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var job = await db.PrintJobs.FromSqlInterpolated($"""
            SELECT * FROM print_jobs
            WHERE "Id" = {jobId} AND "OrganizationId" = {agent.OrganizationId}
            FOR UPDATE
            """).FirstOrDefaultAsync(cancellationToken);
        if (job is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return AgentProblem(StatusCodes.Status404NotFound, "JOB_NOT_FOUND", "Job not found");
        }
        var now = DateTimeOffset.UtcNow;
        if (!job.OwnsAttemptLease(request.AttemptId, leaseId ?? Guid.Empty, agent.Id))
        {
            await transaction.RollbackAsync(cancellationToken);
            return AgentProblem(StatusCodes.Status409Conflict, "ATTEMPT_OR_LEASE_INVALID", "Attempt conflict", "The attempt and lease are not active for this Agent.");
        }
        var payloadHash = CryptoHelper.EventIdentitySha256(
            agent.OrganizationId, agent.Id, jobId,
            job.LeaseId ?? Guid.Empty, request.AttemptId, cid,
            "SPOOLER_COMPLETED", "SPOOLER_COMPLETED");
        var existingEvent = await db.PrintJobEvents.SingleOrDefaultAsync(x =>
            x.PrintJobId == jobId && x.CorrelationId == cid, cancellationToken);
        if (existingEvent is not null)
        {
            var existingMatches = existingEvent.ActorId == agent.Id &&
                existingEvent.AttemptId == request.AttemptId &&
                existingEvent.NewStatus == PrintJobStatus.SpoolerCompleted &&
                existingEvent.EventType.Equals("SpoolerCompleted", StringComparison.OrdinalIgnoreCase);
            if (!existingMatches)
            {
                await transaction.RollbackAsync(cancellationToken);
                return AgentProblem(StatusCodes.Status409Conflict, "IDEMPOTENCY_CONFLICT", "Idempotency conflict", "The correlation ID is already associated with a different event.");
            }
            if (existingEvent.CorrelationPayloadHash is null)
                existingEvent.SetCorrelationPayloadHash(payloadHash);
            else if (!string.Equals(existingEvent.CorrelationPayloadHash, payloadHash, StringComparison.Ordinal))
            {
                await transaction.RollbackAsync(cancellationToken);
                return AgentProblem(StatusCodes.Status409Conflict, "IDEMPOTENCY_CONFLICT", "Idempotency conflict", "The correlation payload conflicts with the original event.");
            }
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Ok();
        }
        if (!job.HasValidAttemptLease(request.AttemptId, leaseId ?? Guid.Empty, agent.Id, now))
        {
            await transaction.RollbackAsync(cancellationToken);
            return AgentProblem(StatusCodes.Status409Conflict, "ATTEMPT_OR_LEASE_INVALID", "Attempt conflict", "The attempt and lease are not active for this Agent.");
        }
        var previous = job.Status;
        if (!job.TransitionTo(PrintJobStatus.SpoolerCompleted, now))
        {
            await transaction.RollbackAsync(cancellationToken);
            return AgentProblem(StatusCodes.Status409Conflict, "INVALID_TRANSITION", "Invalid transition", "Completion requires the job to be accepted by the spooler first.");
        }
        db.PrintJobEvents.Add(new PrintJobEvent(
            Guid.NewGuid(), job.Id, previous, PrintJobStatus.SpoolerCompleted, "SpoolerCompleted", "Agent",
            agent.Id, cid, null, payloadHash, CryptoHelper.AgentEventIdentityVersion, request.AttemptId));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return NoContent();
    }

    [HttpPost("printers/sync")]
    [EnableRateLimiting("agent-auth")]
    public async Task<IActionResult> SyncPrinters([FromBody] PrinterDiscoverySyncRequest request, CancellationToken cancellationToken)
    {
        var agent = await AuthenticateAgentAsync(cancellationToken);
        if (agent is null) return AgentProblem(StatusCodes.Status401Unauthorized, "AGENT_UNAUTHORIZED", "Unauthorized");
        if (request.Printers is null || request.Printers.Length > 1000)
            return ValidationProblem();
        if (request.Printers.Count(printer => printer.IsDefault) > 1)
            return ValidationProblem();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var created = 0;
        var updated = 0;
        var reportedIdentifiers = new HashSet<string>(StringComparer.Ordinal);

        foreach (var item in request.Printers)
        {
            if (string.IsNullOrWhiteSpace(item.SystemIdentifier) || item.SystemIdentifier.Length > 500 ||
                string.IsNullOrWhiteSpace(item.DisplayName) || item.DisplayName.Length > 200 ||
                item.DriverName?.Length > 500 ||
                item.ConnectionType?.Length > 100 ||
                item.CapabilitiesJson?.Length > 16_384 ||
                item.PaperSizes is { Length: > 200 } ||
                item.Capabilities is { Length: > 100 } ||
                item.PaperSizes?.Any(string.IsNullOrWhiteSpace) == true ||
                item.Capabilities?.Any(string.IsNullOrWhiteSpace) == true)
            {
                await transaction.RollbackAsync(cancellationToken);
                return ValidationProblem();
            }
            var paperSizes = item.PaperSizes?.Select(value => value.Trim()).ToArray();
            var capabilities = item.Capabilities?.Select(value => value.Trim()).ToArray();
            if (paperSizes?.Any(value => value.Length > 50) == true
                || capabilities?.Any(value => value.Length > 100) == true
                || (paperSizes is not null && paperSizes.Distinct(StringComparer.OrdinalIgnoreCase).Count() != paperSizes.Length)
                || (capabilities is not null && capabilities.Distinct(StringComparer.OrdinalIgnoreCase).Count() != capabilities.Length))
            {
                await transaction.RollbackAsync(cancellationToken);
                return ValidationProblem();
            }
            string? capabilitiesJson = item.CapabilitiesJson;
            if (capabilities is not null)
                capabilitiesJson = JsonSerializer.Serialize(capabilities);
            else if (!string.IsNullOrWhiteSpace(capabilitiesJson))
            {
                try
                {
                    using var parsedCapabilities = JsonDocument.Parse(capabilitiesJson);
                }
                catch (JsonException)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return ValidationProblem();
                }
            }
            var paperSizesJson = paperSizes is null ? null : JsonSerializer.Serialize(paperSizes);
            var systemIdentifier = item.SystemIdentifier.Trim();
            var driverName = string.IsNullOrWhiteSpace(item.DriverName) ? null : item.DriverName.Trim();
            var connectionType = string.IsNullOrWhiteSpace(item.ConnectionType) ? null : item.ConnectionType.Trim();
            if (!reportedIdentifiers.Add(systemIdentifier))
            {
                await transaction.RollbackAsync(cancellationToken);
                return ValidationProblem();
            }
            var discovery = await db.PrinterDiscoveries.SingleOrDefaultAsync(x =>
                x.OrganizationId == agent.OrganizationId &&
                x.AgentId == agent.Id &&
                x.SystemIdentifier == systemIdentifier, cancellationToken);
            if (discovery is null)
            {
                created++;
            }
            else
            {
                updated++;
            }

            await db.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO printer_discovery
                ("Id","OrganizationId","AgentId","SystemIdentifier","DisplayName","DriverName","ConnectionType","CapabilitiesJson","PaperSizesJson","SupportsColor","SupportsDuplex","IsDefault","Available","DiscoveredAtUtc","LastSyncedAtUtc")
                VALUES ({Guid.NewGuid()}, {agent.OrganizationId}, {agent.Id}, {systemIdentifier}, {item.DisplayName.Trim()}, {driverName}, {connectionType}, {capabilitiesJson}, {paperSizesJson}, {item.SupportsColor}, {item.SupportsDuplex}, {item.IsDefault}, {item.Available}, {now}, {now})
                ON CONFLICT ("OrganizationId","AgentId","SystemIdentifier") DO UPDATE SET
                  "DisplayName" = EXCLUDED."DisplayName",
                  "DriverName" = EXCLUDED."DriverName",
                  "ConnectionType" = EXCLUDED."ConnectionType",
                  "CapabilitiesJson" = EXCLUDED."CapabilitiesJson",
                  "PaperSizesJson" = EXCLUDED."PaperSizesJson",
                  "SupportsColor" = EXCLUDED."SupportsColor",
                  "SupportsDuplex" = EXCLUDED."SupportsDuplex",
                  "IsDefault" = EXCLUDED."IsDefault",
                  "Available" = EXCLUDED."Available",
                  "DiscoveredAtUtc" = EXCLUDED."DiscoveredAtUtc",
                  "LastSyncedAtUtc" = EXCLUDED."LastSyncedAtUtc"
                """, cancellationToken);

            var printer = await db.Printers.SingleOrDefaultAsync(x =>
                x.OrganizationId == agent.OrganizationId &&
                x.AgentId == agent.Id &&
                x.ExternalPrinterIdentifier == systemIdentifier, cancellationToken);
            if (printer is not null && item.Available)
                printer.Observe(now);
        }

        var omitted = await db.PrinterDiscoveries.Where(x =>
            x.OrganizationId == agent.OrganizationId &&
            x.AgentId == agent.Id &&
            x.Available &&
            !reportedIdentifiers.Contains(x.SystemIdentifier)).ToListAsync(cancellationToken);
        foreach (var discovery in omitted)
        {
            discovery.MarkUnavailable(now);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Ok(new PrinterDiscoverySyncResponse(agent.Id, now, reportedIdentifiers.Count, created, updated, omitted.Count));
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

    private ObjectResult AgentProblem(int statusCode, string code, string title, string? detail = null)
    {
        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = detail
        };
        problem.Extensions["code"] = code;
        return StatusCode(statusCode, problem);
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
