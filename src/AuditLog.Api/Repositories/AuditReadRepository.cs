using AuditLog.Api.Data;
using AuditLog.Api.Interface;
using AuditLog.Api.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace AuditLog.Api.Repositories;

public class AuditReadRepository(AuditDbContext db) : IAuditReadRepository
{
    public async Task<IReadOnlyList<AuditEvent>> QueryAsync(
        AuditEventFilter filter, bool descending, int skip, int take, CancellationToken ct = default)
    {
        var query = db.AuditEvents.AsNoTracking().AsQueryable();

        // Each filter is added only when the client sent it, so any combination works.
        if (filter.ActorId is not null)
            query = query.Where(e => e.ActorId == filter.ActorId);
        if (filter.ResourceType is not null)
            query = query.Where(e => e.ResourceType == filter.ResourceType);
        if (filter.ResourceId is not null)
            query = query.Where(e => e.ResourceId == filter.ResourceId);
        if (filter.EventType is not null)
            query = query.Where(e => e.EventType == filter.EventType);
        if (filter.FromUtc is not null)
            query = query.Where(e => e.CreatedAt >= filter.FromUtc);
        if (filter.ToUtc is not null)
            query = query.Where(e => e.CreatedAt < filter.ToUtc);

        // Sequence is the order in which records were written.
        query = descending
            ? query.OrderByDescending(e => e.Sequence)
            : query.OrderBy(e => e.Sequence);

        return await query.Skip(skip).Take(take).ToListAsync(ct);
    }

    public async Task<ChainTip> GetTipAsync(CancellationToken ct = default)
    {
        var rows = await db.Database.SqlQuery<ChainTip>($"""
            SELECT (SELECT max(sequence) FROM audit_events) AS "LastSequence",
                   (SELECT hash FROM chain_head WHERE id = 1) AS "HeadHash"
            """).ToListAsync(ct);
        return rows.Single();
    }

    public async Task<IReadOnlyList<AuditEvent>> GetBatchAsync(
        long afterSequence, long upToSequence, int take, CancellationToken ct = default) =>
        await db.AuditEvents.AsNoTracking()
            .Where(e => e.Sequence > afterSequence && e.Sequence <= upToSequence)
            .OrderBy(e => e.Sequence)
            .Take(take)
            .ToListAsync(ct);
}
