using AuditLog.Api.Data;

namespace AuditLog.Api.Interface;

public interface IAuditReadRepository
{
    // Reads only. It does not take the chain lock.
    // Returns records in sequence order, skipping `skip` records and returning up to `take`.
    Task<IReadOnlyList<AuditEvent>> QueryAsync(
        AuditEventFilter filter, bool descending, int skip, int take, CancellationToken ct = default);
}
