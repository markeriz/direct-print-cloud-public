namespace DirectPrintCloud.Contracts;

public sealed record DocumentResponse(Guid Id, string OriginalFileName, string ContentType, long FileSizeBytes, int? PageCount, string ScanStatus, DateTimeOffset CreatedAtUtc);
