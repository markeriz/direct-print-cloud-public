namespace DirectPrintCloud.Domain.Entities;

public sealed class AuditEvent
{
    public Guid Id { get; private set; }
    public Guid? OrganizationId { get; private set; }
    public Guid? ActorUserId { get; private set; }
    public Guid? ActorAgentId { get; private set; }
    public string Action { get; private set; } = string.Empty;
    public string ResourceType { get; private set; } = string.Empty;
    public Guid? ResourceId { get; private set; }
    public string CorrelationId { get; private set; } = string.Empty;
    public string? MetadataJson { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; } = DateTimeOffset.UtcNow;

    private AuditEvent() { }

    public AuditEvent(Guid id, Guid? organizationId, Guid? actorUserId, Guid? actorAgentId,
        string action, string resourceType, Guid? resourceId, string correlationId, string? metadataJson)
    {
        Id = id;
        OrganizationId = organizationId;
        ActorUserId = actorUserId;
        ActorAgentId = actorAgentId;
        Action = action;
        ResourceType = resourceType;
        ResourceId = resourceId;
        CorrelationId = correlationId;
        MetadataJson = metadataJson;
    }
}
