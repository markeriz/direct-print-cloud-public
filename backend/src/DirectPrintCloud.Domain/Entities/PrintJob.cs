using DirectPrintCloud.Domain.Enums;

namespace DirectPrintCloud.Domain.Entities;

public sealed class PrintJob
{
    public Guid Id { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Organization Organization { get; private set; } = null!;
    public Guid DocumentId { get; private set; }
    public Document Document { get; private set; } = null!;
    public Guid PrinterId { get; private set; }
    public Printer Printer { get; private set; } = null!;
    public Guid RequestedByUserId { get; private set; }
    public User RequestedByUser { get; private set; } = null!;
    public string IdempotencyKey { get; private set; } = string.Empty;
    public PrintJobStatus Status { get; private set; } = PrintJobStatus.Queued;
    public int Copies { get; private set; } = 1;
    public string PaperSize { get; private set; } = "A4";
    public string Orientation { get; private set; } = "Portrait";
    public string ColorMode { get; private set; } = "Mono";
    public string DuplexMode { get; private set; } = "None";
    public int Priority { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAtUtc { get; private set; }
    public Guid? LeaseId { get; private set; }
    public DateTimeOffset? LeaseExpiresAtUtc { get; private set; }
    public Guid? ActiveAttemptId { get; private set; }
    public Guid? AssignedAgentId { get; private set; }
    public Agent? AssignedAgent { get; private set; }
    public int AttemptCount { get; private set; }
    public string? LastErrorCode { get; private set; }
    public string? LastErrorMessage { get; private set; }

    private PrintJob() { }

    public PrintJob(Guid id, Guid organizationId, Guid documentId, Guid printerId, Guid requestedByUserId,
        string idempotencyKey, int copies, string paperSize, string orientation, string colorMode,
        string duplexMode, int priority, DateTimeOffset expiresAtUtc)
    {
        Id = id;
        OrganizationId = organizationId;
        DocumentId = documentId;
        PrinterId = printerId;
        RequestedByUserId = requestedByUserId;
        IdempotencyKey = idempotencyKey;
        Copies = copies;
        PaperSize = paperSize;
        Orientation = orientation;
        ColorMode = colorMode;
        DuplexMode = duplexMode;
        Priority = priority;
        ExpiresAtUtc = expiresAtUtc;
    }

    public static bool IsAllowedTransition(PrintJobStatus from, PrintJobStatus to) => from switch
    {
        PrintJobStatus.Queued => to is PrintJobStatus.Claimed or PrintJobStatus.Cancelled or PrintJobStatus.Expired or PrintJobStatus.Failed,
        PrintJobStatus.Claimed => to is PrintJobStatus.Downloading or PrintJobStatus.Cancelled or PrintJobStatus.Failed or PrintJobStatus.Queued or PrintJobStatus.Expired,
        PrintJobStatus.Downloading => to is PrintJobStatus.Prepared or PrintJobStatus.Cancelled or PrintJobStatus.Failed or PrintJobStatus.Unknown,
        PrintJobStatus.Prepared => to is PrintJobStatus.Submitting or PrintJobStatus.Cancelled or PrintJobStatus.Failed or PrintJobStatus.Unknown,
        PrintJobStatus.Submitting => to is PrintJobStatus.SubmittedToSpooler or PrintJobStatus.Failed or PrintJobStatus.Unknown,
        PrintJobStatus.SubmittedToSpooler => to is PrintJobStatus.SpoolerCompleted or PrintJobStatus.Failed or PrintJobStatus.Unknown,
        PrintJobStatus.SpoolerCompleted => false,
        PrintJobStatus.Failed => false,
        PrintJobStatus.Cancelled => false,
        PrintJobStatus.Expired => false,
        PrintJobStatus.Unknown => to is PrintJobStatus.Failed or PrintJobStatus.Unknown,
        _ => false
    };

    public bool Cancel(DateTimeOffset now)
    {
        if (Status is PrintJobStatus.Submitting or PrintJobStatus.SubmittedToSpooler or
            PrintJobStatus.SpoolerCompleted or PrintJobStatus.Cancelled or PrintJobStatus.Expired)
            return false;
        Status = PrintJobStatus.Cancelled;
        UpdatedAtUtc = now;
        LeaseId = null;
        LeaseExpiresAtUtc = null;
        AssignedAgentId = null;
        return true;
    }

    public bool TransitionTo(PrintJobStatus status, DateTimeOffset now)
    {
        if (!IsAllowedTransition(Status, status)) return false;
        Status = status;
        UpdatedAtUtc = now;
        return true;
    }

    public bool Claim(Guid leaseId, Guid agentId, DateTimeOffset leaseExpiresAtUtc, DateTimeOffset now)
        => Claim(leaseId, Guid.NewGuid(), agentId, leaseExpiresAtUtc, now);

    public bool Claim(Guid leaseId, Guid attemptId, Guid agentId, DateTimeOffset leaseExpiresAtUtc, DateTimeOffset now)
    {
        if (Status != PrintJobStatus.Queued || leaseId == Guid.Empty || attemptId == Guid.Empty || agentId == Guid.Empty) return false;
        Status = PrintJobStatus.Claimed;
        LeaseId = leaseId;
        ActiveAttemptId = attemptId;
        LeaseExpiresAtUtc = leaseExpiresAtUtc;
        AssignedAgentId = agentId;
        AttemptCount++;
        UpdatedAtUtc = now;
        return true;
    }

    public bool RenewLease(Guid leaseId, Guid agentId, DateTimeOffset leaseExpiresAtUtc, DateTimeOffset now)
    {
        if (LeaseId != leaseId || AssignedAgentId != agentId || LeaseExpiresAtUtc <= now) return false;
        if (Status is not (PrintJobStatus.Claimed or PrintJobStatus.Downloading or PrintJobStatus.Prepared)) return false;
        LeaseExpiresAtUtc = leaseExpiresAtUtc;
        UpdatedAtUtc = now;
        return true;
    }

    public bool HasValidLease(Guid leaseId, Guid agentId, DateTimeOffset now)
        => LeaseId == leaseId &&
           AssignedAgentId == agentId &&
           LeaseExpiresAtUtc.HasValue &&
           LeaseExpiresAtUtc.Value > now;

    public bool HasValidAttemptLease(Guid attemptId, Guid leaseId, Guid agentId, DateTimeOffset now)
        => OwnsAttemptLease(attemptId, leaseId, agentId) && HasValidLease(leaseId, agentId, now);

    public bool OwnsAttemptLease(Guid attemptId, Guid leaseId, Guid agentId)
        => ActiveAttemptId == attemptId && LeaseId == leaseId && AssignedAgentId == agentId;

    public bool RequeueAfterSafeLeaseExpiry(DateTimeOffset now)
    {
        if (Status is not (PrintJobStatus.Claimed or PrintJobStatus.Downloading or PrintJobStatus.Prepared)) return false;
        Status = PrintJobStatus.Queued;
        LeaseId = null;
        ActiveAttemptId = null;
        LeaseExpiresAtUtc = null;
        AssignedAgentId = null;
        UpdatedAtUtc = now;
        return true;
    }

    public bool MarkAmbiguousSubmissionUnknown(DateTimeOffset now)
    {
        if (Status is not (PrintJobStatus.Submitting or PrintJobStatus.SubmittedToSpooler)) return false;
        Status = PrintJobStatus.Unknown;
        LeaseId = null;
        LeaseExpiresAtUtc = null;
        AssignedAgentId = null;
        UpdatedAtUtc = now;
        return true;
    }

    public void SetError(string code, string? message, DateTimeOffset now)
    {
        LastErrorCode = code;
        LastErrorMessage = message;
        UpdatedAtUtc = now;
    }
}
