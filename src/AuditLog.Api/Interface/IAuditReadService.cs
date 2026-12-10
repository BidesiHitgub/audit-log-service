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

public record VerifyViolation(long Sequence, string Type);

// RecordsChecked is the number of records that were found valid. FirstViolation is null when the chain is intact.
public record VerifyResult(bool Intact, long RecordsChecked, VerifyViolation? FirstViolation);

public interface IAuditReadService
{
    Task<QueryResult> QueryAsync(AuditEventQuery query, CancellationToken ct = default);

    Task<VerifyResult> VerifyAsync(CancellationToken ct = default);
}