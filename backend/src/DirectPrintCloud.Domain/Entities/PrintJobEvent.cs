using DirectPrintCloud.Domain.Enums;

namespace DirectPrintCloud.Domain.Entities;

public sealed class PrintJobEvent
{
    public Guid Id { get; private set; }
    public Guid PrintJobId { get; private set; }
    public PrintJob PrintJob { get; private set; } = null!;
    public PrintJobStatus? PreviousStatus { get; private set; }
    public PrintJobStatus NewStatus { get; private set; }
    public string EventType { get; private set; } = string.Empty;
    public string ActorType { get; private set; } = string.Empty;
    public Guid? ActorId { get; private set; }
    public string CorrelationId { get; private set; } = string.Empty;
    public string? MetadataJson { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;

    private PrintJobEvent() { }

    public PrintJobEvent(Guid id, Guid printJobId, PrintJobStatus? previousStatus, PrintJobStatus newStatus,
        string eventType, string actorType, Guid? actorId, string correlationId, string? metadataJson)
    {
        Id = id;
        PrintJobId = printJobId;
        PreviousStatus = previousStatus;
        NewStatus = newStatus;
        EventType = eventType;
        ActorType = actorType;
        ActorId = actorId;
        CorrelationId = correlationId;
        MetadataJson = metadataJson;
    }
}
