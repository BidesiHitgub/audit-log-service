using AuditLog.Api.Data;

namespace AuditLog.Api.Interface;

public interface IAuditTransaction : IAsyncDisposable
{
    Task CommitAsync(CancellationToken ct = default);
}
public interface IAuditRepository
{
    // Starts a transaction and takes the chain lock. The lock is released when the transaction ends.
    Task<IAuditTransaction> BeginAppendAsync(CancellationToken ct = default);

    Task<AuditEvent?> FindByIdempotencyKeyAsync(string idempotencyKey, CancellationToken ct = default);

    Task<AuditEvent?> GetLastAsync(CancellationToken ct = default);

    Task AddAsync(AuditEvent entity, CancellationToken ct = default);
}
