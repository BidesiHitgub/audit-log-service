using AuditLog.Api.Data;
using AuditLog.Api.Hashing;
using AuditLog.Api.Helper;
using AuditLog.Api.Interface;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AuditLog.Api.Repositories;

public class AuditRepository(AuditDbContext db) : IAuditRepository
{
    public async Task<IAuditTransaction> BeginAppendAsync(CancellationToken ct = default)
    {
        var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            // Only one transaction at a time can hold this lock. Others wait here until it ends.
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({CommonConstants.ChainLockKey})", ct);
        }
        catch
        {
            await tx.DisposeAsync();
            throw;
        }
        return new EfTransaction(tx);
    }

    public Task<AuditEvent?> FindByIdempotencyKeyAsync(string idempotencyKey, CancellationToken ct = default) =>
        db.AuditEvents.AsNoTracking().FirstOrDefaultAsync(e => e.IdempotencyKey == idempotencyKey, ct);

    public Task<AuditEvent?> GetLastAsync(CancellationToken ct = default) =>
        db.AuditEvents.AsNoTracking().OrderByDescending(e => e.Sequence).FirstOrDefaultAsync(ct);

    public async Task AddAsync(AuditEvent entity, CancellationToken ct = default)
    {
        db.AuditEvents.Add(entity);
        await db.SaveChangesAsync(ct);
    }

    public async Task SetHeadAsync(string hash, CancellationToken ct = default)
    {
        await db.Database.ExecuteSqlAsync(
            $"INSERT INTO chain_head (id, hash) VALUES (1, {hash}) ON CONFLICT (id) DO UPDATE SET hash = EXCLUDED.hash", ct);
    }

    public async Task AddSensitiveValuesAsync(IReadOnlyList<SensitiveValue> values, CancellationToken ct = default)
    {
        if (values.Count == 0) return;
        db.SensitiveValues.AddRange(values);
        await db.SaveChangesAsync(ct);
    }

    // It does not take the chain lock. It only changes the flag of old records, not new ones.
    public async Task<int> ArchiveOlderThanAsync(DateTime cutoffUtc, DateTime archivedAtUtc, CancellationToken ct = default) =>
        await db.AuditEvents
            .Where(e => e.ArchivedAt == null && e.CreatedAt < cutoffUtc)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.ArchivedAt, (DateTime?)archivedAtUtc), ct);

    public async Task<int> RedactSensitiveValueAsync(long sequence, string fieldPath, DateTime redactedAtUtc, CancellationToken ct = default) =>
    await db.SensitiveValues
        .Where(v => v.Sequence == sequence && v.FieldPath == fieldPath && v.RedactedAt == null)
        .ExecuteUpdateAsync(s => s
            .SetProperty(v => v.Value, (string?)null)
            .SetProperty(v => v.RedactedAt, (DateTime?)redactedAtUtc), ct);

    public Task<bool> SensitiveValueExistsAsync(long sequence, string fieldPath, CancellationToken ct = default) =>
        db.SensitiveValues.AsNoTracking().AnyAsync(v => v.Sequence == sequence && v.FieldPath == fieldPath, ct);

    // Wraps the EF transaction so the service does not depend on EF types.
    private sealed class EfTransaction(IDbContextTransaction tx) : IAuditTransaction
    {
        public Task CommitAsync(CancellationToken ct = default) => tx.CommitAsync(ct);
        public ValueTask DisposeAsync() => tx.DisposeAsync();
    }
}