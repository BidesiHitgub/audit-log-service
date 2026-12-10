using AuditLog.Api.Data;
using AuditLog.Api.Model.Request;

namespace AuditLog.Api.Interfaces;

public enum QueryOutcome { Ok, Invalid }

// Items, Page and PageSize are set for Ok. Errors is set for Invalid.
public record QueryResult(
    QueryOutcome Outcome,
    IReadOnlyList<AuditEvent>? Items,
    int Page,
    int PageSize,
    IReadOnlyList<string>? Errors = null);

/// <summary>
/// 
/// </summary>
public interface IAuditReadService
{
    Task<QueryResult> QueryAsync(AuditEventQuery query, CancellationToken ct = default);
}
