namespace AuditLog.Api.Models.RequestModel;

// Query string parameters of GET /audit/export. Send exactly one of them.
public class ExportQuery
{
    public string? ResourceId { get; set; }
    public string? ActorId { get; set; }
}