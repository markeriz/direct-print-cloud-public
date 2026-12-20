using DirectPrintCloud.Contracts;
using DirectPrintCloud.Domain.Entities;
using DirectPrintCloud.Domain.Enums;
using DirectPrintCloud.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Security.Claims;
using DirectPrintCloud.Api.Security;

namespace DirectPrintCloud.Api.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/printers")]
public sealed class PrintersController(DirectPrintCloudDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken cancellationToken = default)
    {
        var context = await ResolveContextAsync(0, cancellationToken);
        if (context is null) return Forbid();
        page = Math.Clamp(page, 1, int.MaxValue); pageSize = Math.Clamp(pageSize, 1, 100);
        var items = await db.Printers.Where(x => x.OrganizationId == context.OrganizationId)
            .OrderBy(x => x.Name).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new PrinterResponse(x.Id, x.Name, x.Description, x.AgentId, x.ExternalPrinterIdentifier, x.IsActive, x.ApprovalStatus.ToString())).ToListAsync(cancellationToken);
        return Ok(items);
    }

    [HttpGet("{printerId:guid}")]
    public async Task<IActionResult> Get(Guid printerId, CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(0, cancellationToken);
        if (context is null) return Forbid();
        var printer = await db.Printers.SingleOrDefaultAsync(x => x.Id == printerId && x.OrganizationId == context.OrganizationId, cancellationToken);
        return printer is null ? NotFound() : Ok(ToResponse(printer));
    }

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreatePrinterRequest request, CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(1, cancellationToken);
        if (context is null) return Forbid();
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > 200) return ValidationProblem();
        if (request.AgentId.HasValue && !await db.Agents.AnyAsync(x => x.Id == request.AgentId && x.OrganizationId == context.OrganizationId, cancellationToken))
            return Problem("Agent was not found in this organization.", statusCode: 404, title: "Not found");
        if (!string.IsNullOrWhiteSpace(request.ExternalPrinterIdentifier) &&
            await db.Printers.AnyAsync(x => x.OrganizationId == context.OrganizationId && x.ExternalPrinterIdentifier == request.ExternalPrinterIdentifier!.Trim(), cancellationToken))
            return Problem("Printer identity already exists.", statusCode: 409, title: "Conflict");
        var printer = new Printer(Guid.NewGuid(), context.OrganizationId, request.Name, request.Description, request.AgentId, request.ExternalPrinterIdentifier);
        db.Printers.Add(printer);
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), context.OrganizationId, context.UserId, null, "printer.created", "Printer", printer.Id, HttpContext.TraceIdentifier, null));
        await db.SaveChangesAsync(cancellationToken);
        return CreatedAtAction(nameof(Get), new { printerId = printer.Id }, ToResponse(printer));
    }

    [HttpPatch("{printerId:guid}")]
    public async Task<IActionResult> Update(Guid printerId, [FromBody] UpdatePrinterRequest request, CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(1, cancellationToken);
        if (context is null) return Forbid();
        if (string.IsNullOrWhiteSpace(request.Name) || request.Name.Length > 200) return ValidationProblem();
        var printer = await db.Printers.SingleOrDefaultAsync(x => x.Id == printerId && x.OrganizationId == context.OrganizationId, cancellationToken);
        if (printer is null) return NotFound();
        if (!string.IsNullOrWhiteSpace(request.ExternalPrinterIdentifier) &&
            await db.Printers.AnyAsync(x => x.OrganizationId == context.OrganizationId && x.Id != printerId && x.ExternalPrinterIdentifier == request.ExternalPrinterIdentifier!.Trim(), cancellationToken))
            return Problem("Printer identity already exists.", statusCode: 409, title: "Conflict");
        if (request.AgentId.HasValue && !await db.Agents.AnyAsync(x => x.Id == request.AgentId && x.OrganizationId == context.OrganizationId, cancellationToken))
            return Problem("Agent was not found in this organization.", statusCode: 404, title: "Not found");
        printer.UpdateConfiguration(request.Name, request.Description, request.AgentId, request.ExternalPrinterIdentifier, request.IsActive, DateTimeOffset.UtcNow);
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), context.OrganizationId, context.UserId, null, "printer.updated", "Printer", printer.Id, HttpContext.TraceIdentifier, null));
        await db.SaveChangesAsync(cancellationToken);
        return Ok(ToResponse(printer));
    }

    [HttpPost("{printerId:guid}/approve")]
    public async Task<IActionResult> Approve(Guid printerId, CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(1, cancellationToken);
        if (context is null) return Forbid();
        var printer = await db.Printers.SingleOrDefaultAsync(x => x.Id == printerId && x.OrganizationId == context.OrganizationId, cancellationToken);
        if (printer is null) return NotFound();
        printer.Approve(printer.AgentId, DateTimeOffset.UtcNow);
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), context.OrganizationId, context.UserId, null, "printer.approved", "Printer", printer.Id, HttpContext.TraceIdentifier, null));
        await db.SaveChangesAsync(cancellationToken);
        return Ok(ToResponse(printer));
    }

    [HttpPost("{printerId:guid}/reject")]
    public async Task<IActionResult> Reject(Guid printerId, CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(1, cancellationToken);
        if (context is null) return Forbid();
        var printer = await db.Printers.SingleOrDefaultAsync(x => x.Id == printerId && x.OrganizationId == context.OrganizationId, cancellationToken);
        if (printer is null) return NotFound();
        printer.Reject(DateTimeOffset.UtcNow);
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), context.OrganizationId, context.UserId, null, "printer.rejected", "Printer", printer.Id, HttpContext.TraceIdentifier, null));
        await db.SaveChangesAsync(cancellationToken);
        return Ok(ToResponse(printer));
    }

    [HttpPost("{printerId:guid}/disable")]
    public async Task<IActionResult> Disable(Guid printerId, CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(1, cancellationToken);
        if (context is null) return Forbid();
        var printer = await db.Printers.SingleOrDefaultAsync(x => x.Id == printerId && x.OrganizationId == context.OrganizationId, cancellationToken);
        if (printer is null) return NotFound();
        printer.Disable(DateTimeOffset.UtcNow);
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), context.OrganizationId, context.UserId, null, "printer.disabled", "Printer", printer.Id, HttpContext.TraceIdentifier, null));
        await db.SaveChangesAsync(cancellationToken);
        return Ok(ToResponse(printer));
    }

    private static PrinterResponse ToResponse(Printer printer) => new(printer.Id, printer.Name, printer.Description, printer.AgentId, printer.ExternalPrinterIdentifier, printer.IsActive, printer.ApprovalStatus.ToString());

    private async Task<OrganizationContextResult?> ResolveContextAsync(int minimum, CancellationToken cancellationToken)
    {
        var userValue = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(userValue, out var userId)) return null;
        Guid organizationId;
        if (Security.OrganizationContext.TryGetOrganizationId(Request, out var headerId)) organizationId = headerId;
        else if (!Guid.TryParse(User.FindFirstValue("organization_id"), out organizationId)) return null;
        var membership = await db.OrganizationMemberships.SingleOrDefaultAsync(x => x.OrganizationId == organizationId && x.UserId == userId && x.IsActive, cancellationToken);
        if (membership is null) return null;
        if (minimum == 1 && membership.Role is not (OrganizationRole.Owner or OrganizationRole.Admin)) return null;
        return new OrganizationContextResult(organizationId, userId);
    }
}
