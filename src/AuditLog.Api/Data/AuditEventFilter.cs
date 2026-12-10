namespace AuditLog.Api.Data;

public record AuditEventFilter(
    string? ActorId,
    string? ResourceType,
    string? ResourceId,
    string? EventType,
    DateTime? FromUtc,
    DateTime? ToUtc,
    bool IncludeArchived = false);