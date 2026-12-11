namespace AuditLog.Api.Model.Request;

// Query string parameters of GET /compliance/accounts/{accountId}/access.
// From and To are required. Both are checked in the service, so the answer is a clear 400.
public class ComplianceAccessQuery
{
    public DateTime? From { get; set; }     // createdAt >= From
    public DateTime? To { get; set; }       // createdAt < To
    public int? Page { get; set; }          // starts at 1
    public int? PageSize { get; set; }
}