using AuditLog.Api.Data;

namespace AuditLog.Api.Interfaces;

public interface IAuditReadRepository
{
    // Reads only. None of these methods takes the chain lock.

    // Returns records in sequence order, skipping `skip` records and returning up to `take`.
    Task<IReadOnlyList<AuditEvent>> QueryAsync(
        AuditEventFilter filter, bool descending, int skip, int take, CancellationToken ct = default);

    // The last sequence and the chain head, read in one statement so that both belong to the same moment.
    Task<ChainTip> GetTipAsync(CancellationToken ct = default);

    // Records with afterSequence < sequence <= upToSequence, in sequence order, up to `take`.
    Task<IReadOnlyList<AuditEvent>> GetBatchAsync(
        long afterSequence, long upToSequence, int take, CancellationToken ct = default);

    // Records of one resource or one actor, archived ones included, in sequence order, up to `take`.
    Task<IReadOnlyList<AuditEvent>> GetForExportAsync(
        string? resourceId, string? actorId, int take, CancellationToken ct = default);
}