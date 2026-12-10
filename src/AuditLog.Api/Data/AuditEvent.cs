namespace AuditLog.Api.Data;

/// <summary>
/// 
/// </summary>
public class AuditEvent
{
    public long Sequence { get; set; }
    public required string IdempotencyKey { get; set; }
    public required string EventType { get; set; }
    public required string ActorId { get; set; }
    public required string ResourceType { get; set; }
    public required string ResourceId { get; set; }
    public required string Payload { get; set; }      // JSON text, stored as jsonb
    public DateTime CreatedAt { get; set; }           // set by the server (UTC)
    public required string ContentHash { get; set; }
    public required string PreviousHash { get; set; }
    public required string RecordHash { get; set; }
    public DateTime? ArchivedAt { get; set; }
}
