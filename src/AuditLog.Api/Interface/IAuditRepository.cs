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

    // Replaces the hash in the one-row chain_head table. Call it inside the append transaction.
    Task SetHeadAsync(string hash, CancellationToken ct = default);

    // Marks records created before the cutoff as archived, and returns how many were marked now.
    // Only archived_at changes, and it is not part of any hash.
    Task<int> ArchiveOlderThanAsync(DateTime cutoffUtc, DateTime archivedAtUtc, CancellationToken ct = default);
}