namespace AuditLog.Api.Model.Request;

// Query string parameters of GET /audit/events. All of them are optional.
public class AuditEventQuery
{
    public string? ActorId { get; set; }
    public string? ResourceType { get; set; }
    public string? ResourceId { get; set; }
    public string? EventType { get; set; }
    public DateTime? From { get; set; }     // createdAt >= From
    public DateTime? To { get; set; }       // createdAt < To
    public string? Order { get; set; }      // "asc" (default) or "desc"
    public int? Page { get; set; }          // starts at 1
    public int? PageSize { get; set; }
    public bool? IncludeArchived { get; set; }   // archived records are hidden unless this is true
}