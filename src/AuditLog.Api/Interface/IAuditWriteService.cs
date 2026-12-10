using AuditLog.Api.Data;
using AuditLog.Api.Model.Request;

namespace AuditLog.Api.Interface;
/// <summary>
/// 
/// </summary>
public enum WriteOutcome { Created, Duplicate, Conflict, Invalid }

// Event is set for Created and Duplicate. Errors is set for Invalid.
public record WriteResult(WriteOutcome Outcome, AuditEvent? Event, IReadOnlyList<string>? Errors = null);
/// <summary>
/// 
/// </summary>
public interface IAuditWriteService
{
    Task<WriteResult> WriteAsync(string idempotencyKey, CreateAuditEventRequest request, CancellationToken ct = default);
}
