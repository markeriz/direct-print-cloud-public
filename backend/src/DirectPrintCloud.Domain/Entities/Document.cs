using DirectPrintCloud.Domain.Enums;

namespace DirectPrintCloud.Domain.Entities;

public sealed class Document
{
    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Organization Organization { get; private set; } = null!;
    public Guid UploadedByUserId { get; private set; }
    public User UploadedByUser { get; private set; } = null!;
    public string OriginalFileName { get; private set; } = string.Empty;
    public string StorageKey { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = "application/pdf";
    public long FileSizeBytes { get; private set; }
    public string Sha256 { get; private set; } = string.Empty;
    public int? PageCount { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ExpiresAtUtc { get; private set; }
    public DocumentScanStatus ScanStatus { get; private set; } = DocumentScanStatus.Pending;

    private Document() { }

    public Document(Guid id, Guid organizationId, Guid uploadedByUserId, string originalFileName,
        string storageKey, string contentType, long fileSizeBytes, string sha256, int? pageCount)
    {
        Id = id;
        OrganizationId = organizationId;
        UploadedByUserId = uploadedByUserId;
        OriginalFileName = originalFileName;
        StorageKey = storageKey;
        ContentType = contentType;
        FileSizeBytes = fileSizeBytes;
        Sha256 = sha256;
        PageCount = pageCount;
    }

    public void Accept(int? pageCount) { PageCount = pageCount; ScanStatus = DocumentScanStatus.Accepted; }
    public void Reject() => ScanStatus = DocumentScanStatus.Rejected;
    public void MarkFailed() => ScanStatus = DocumentScanStatus.Failed;
    public void SetExpiry(DateTimeOffset? expiresAtUtc) => ExpiresAtUtc = expiresAtUtc;
}
