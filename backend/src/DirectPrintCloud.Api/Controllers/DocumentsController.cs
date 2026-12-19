using System.Security.Claims;
using DirectPrintCloud.Api.Security;
using DirectPrintCloud.Api.Services;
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
[Route("api/v1/documents")]
public sealed class DocumentsController(DirectPrintCloudDbContext db, IConfiguration configuration) : ControllerBase
{
    [RequestSizeLimit(26_214_400)]
    [RequestFormLimits(MultipartBodyLengthLimit = 26_214_400)]
    [HttpPost]
    [Consumes("multipart/form-data")]
    public async Task<IActionResult> Upload(IFormFile file, CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(cancellationToken);
        if (context is null) return Forbid();
        if (file is null || file.Length == 0) return ValidationProblem();
        if (file.Length > 25 * 1024 * 1024) return Problem("File exceeds the 25 MB limit.", statusCode: 413, title: "Payload too large");

        await using var memory = new MemoryStream();
        await file.CopyToAsync(memory, cancellationToken);
        var bytes = memory.ToArray();
        if (!PdfValidator.IsValid(bytes, out var pageCount, out var reason))
            return Problem(reason, statusCode: 415, title: "Invalid PDF");
        var maxPages = configuration.GetValue("DocumentStorage:MaxPageCount", 500);
        if (pageCount.HasValue && pageCount.Value > maxPages)
            return Problem("PDF exceeds the maximum page count.", statusCode: 413, title: "Payload too large");

        var root = configuration["DocumentStorage:RootPath"];
        if (string.IsNullOrWhiteSpace(root)) return Problem("Document storage is not configured.", statusCode: 500, title: "Storage unavailable");
        var fullRoot = Path.GetFullPath(root);
        var tempRoot = Path.GetFullPath(AppContext.BaseDirectory);
        if (fullRoot.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase) && !fullRoot.Equals(Path.Combine(tempRoot, "App_Data", "documents"), StringComparison.OrdinalIgnoreCase))
            return Problem("Document storage is not configured safely.", statusCode: 500, title: "Storage unavailable");

        Directory.CreateDirectory(fullRoot);
        var storageKey = $"{context.OrganizationId:N}/{Guid.NewGuid():N}.pdf";
        var destination = DocumentStorageService.ResolveContainedPath(fullRoot, storageKey);
        if (destination is null)
            return Problem("Invalid document storage path.", statusCode: 500, title: "Storage unavailable");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temp = destination + ".tmp";
        await System.IO.File.WriteAllBytesAsync(temp, bytes, cancellationToken);
        System.IO.File.Move(temp, destination, false);

        var document = new Document(Guid.NewGuid(), context.OrganizationId, context.UserId!.Value, file.FileName,
            storageKey, "application/pdf", bytes.LongLength, CryptoHelper.Sha256Hex(bytes), pageCount);
        document.Accept(pageCount);
        db.Documents.Add(document);
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), context.OrganizationId, context.UserId, null, "document.uploaded", "Document", document.Id, HttpContext.TraceIdentifier, null));
        await db.SaveChangesAsync(cancellationToken);
        return CreatedAtAction(nameof(Get), new { documentId = document.Id }, ToResponse(document));
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] int page = 1, [FromQuery] int pageSize = 50, CancellationToken cancellationToken = default)
    {
        var context = await ResolveContextAsync(cancellationToken);
        if (context is null) return Forbid();
        page = Math.Clamp(page, 1, int.MaxValue); pageSize = Math.Clamp(pageSize, 1, 100);
        var documents = await db.Documents.Where(x => x.OrganizationId == context.OrganizationId)
            .OrderByDescending(x => x.CreatedAtUtc).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(x => new DocumentResponse(x.Id, x.OriginalFileName, x.ContentType, x.FileSizeBytes, x.PageCount, x.ScanStatus.ToString(), x.CreatedAtUtc)).ToListAsync(cancellationToken);
        return Ok(documents);
    }

    [HttpGet("{documentId:guid}")]
    public async Task<IActionResult> Get(Guid documentId, CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(cancellationToken);
        if (context is null) return Forbid();
        var document = await db.Documents.SingleOrDefaultAsync(x => x.Id == documentId && x.OrganizationId == context.OrganizationId, cancellationToken);
        return document is null ? NotFound() : Ok(ToResponse(document));
    }

    [HttpDelete("{documentId:guid}")]
    public async Task<IActionResult> Delete(Guid documentId, CancellationToken cancellationToken)
    {
        var context = await ResolveContextAsync(cancellationToken);
        if (context is null) return Forbid();
        var document = await db.Documents.SingleOrDefaultAsync(x => x.Id == documentId && x.OrganizationId == context.OrganizationId, cancellationToken);
        if (document is null) return NotFound();
        var root = configuration["DocumentStorage:RootPath"];
        string? path = null;
        if (!string.IsNullOrWhiteSpace(root))
        {
            path = DocumentStorageService.ResolveContainedPath(root, document.StorageKey);
            if (path is null)
                return Problem("Invalid document storage path.", statusCode: 500, title: "Storage unavailable");
        }
        var active = await db.PrintJobs.AnyAsync(x => x.DocumentId == documentId &&
            x.Status != PrintJobStatus.SpoolerCompleted &&
            x.Status != PrintJobStatus.Failed &&
            x.Status != PrintJobStatus.Cancelled &&
            x.Status != PrintJobStatus.Expired, cancellationToken);
        if (active) return Problem("Document is referenced by an active print job.", statusCode: 409, title: "Conflict");
        db.Documents.Remove(document);
        db.AuditEvents.Add(new AuditEvent(Guid.NewGuid(), context.OrganizationId, context.UserId, null, "document.deleted", "Document", document.Id, HttpContext.TraceIdentifier, null));
        await db.SaveChangesAsync(cancellationToken);
        if (path is not null && System.IO.File.Exists(path)) System.IO.File.Delete(path);
        return NoContent();
    }

    private static DocumentResponse ToResponse(Document document) => new(document.Id, document.OriginalFileName, document.ContentType, document.FileSizeBytes, document.PageCount, document.ScanStatus.ToString(), document.CreatedAtUtc);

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

public static class PdfValidator
{
    public static bool IsValid(byte[] bytes, out int? pageCount, out string reason)
    {
        pageCount = null;
        if (bytes.Length < 8 || bytes[0] != '%' || bytes[1] != 'P' || bytes[2] != 'D' || bytes[3] != 'F' || bytes[4] != '-' )
        {
            reason = "File is not a valid PDF.";
            return false;
        }
        if (!Contains(bytes, "%PDF-") || !Contains(bytes, "%%EOF"))
        {
            reason = "PDF structure is incomplete.";
            return false;
        }
        if (Contains(bytes, "/Encrypt"))
        {
            reason = "Encrypted PDFs are not supported.";
            return false;
        }
        var text = System.Text.Encoding.Latin1.GetString(bytes);
        var count = 0;
        foreach (System.Text.RegularExpressions.Match match in System.Text.RegularExpressions.Regex.Matches(text, "/Type\\s*/Page\\b"))
            count++;
        if (count > 0) pageCount = count;
        reason = string.Empty;
        return true;
    }

    private static bool Contains(byte[] bytes, string marker)
    {
        var needle = System.Text.Encoding.ASCII.GetBytes(marker);
        for (var i = 0; i <= bytes.Length - needle.Length; i++)
        {
            var match = true;
            for (var j = 0; j < needle.Length; j++)
                if (bytes[i + j] != needle[j]) { match = false; break; }
            if (match) return true;
        }
        return false;
    }
}
