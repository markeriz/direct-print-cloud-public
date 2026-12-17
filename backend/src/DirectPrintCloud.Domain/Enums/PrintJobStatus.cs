namespace DirectPrintCloud.Domain.Enums;
public enum PrintJobStatus
{
    Queued = 1, Claimed = 2, Downloading = 3, Prepared = 4, Submitting = 5,
    SubmittedToSpooler = 6, SpoolerCompleted = 7, Failed = 8, Cancelled = 9,
    Expired = 10, Unknown = 11
}
