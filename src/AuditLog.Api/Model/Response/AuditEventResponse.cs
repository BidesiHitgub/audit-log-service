using AuditLog.Api.Data;
using System.Text.Json;

namespace AuditLog.Api.Model.Response;

public record AuditEventResponse(long Sequence,
string IdempotencyKey,
string EventType,
string ActorId,
string ResourceType,
string ResourceId,
JsonElement Payload,
DateTime CreatedAt,
string ContentHash,
string PreviousHash,
string RecordHash)
{
    public static AuditEventResponse From(AuditEvent e) => new(
        e.Sequence, e.IdempotencyKey, e.EventType, e.ActorId, e.ResourceType, e.ResourceId,
        JsonSerializer.Deserialize<JsonElement>(e.Payload),
        e.CreatedAt, e.ContentHash, e.PreviousHash, e.RecordHash);
}
