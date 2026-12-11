using System.Text.Json;

namespace AuditLog.Api.Models.ResponseModel;

public record ExportScope(string Type, string Value);   // Type is "resourceId" or "actorId"

// Times are text in the format that was hashed, so the receiver hashes exactly what it sees.
public record ExportRecord(
    long Sequence,
    string EventType,
    string ActorId,
    string ResourceType,
    string ResourceId,
    JsonElement Payload,
    string CreatedAt,
    string ContentHash,
    string PreviousHash,
    string RecordHash,
    string ExportHash);

public record ExportBundle(
    string Format,
    string ExportedAt,
    ExportScope Scope,
    int RecordCount,
    IReadOnlyList<ExportRecord> Records,
    string BundleHash);