namespace AuditLog.Api.Model.Response;

// One recorded access. It has no payload, so a regulator never sees a sensitive value.
public record ComplianceAccessEntry(
    long Sequence,
    DateTime CreatedAt,
    string ActorId,
    string EventType,
    string ResourceId,
    DateTime? ArchivedAt);

public record ComplianceAccessReport(
    string AccountId,
    DateTime From,
    DateTime To,
    int Page,
    int PageSize,
    IReadOnlyList<ComplianceAccessEntry> Entries);