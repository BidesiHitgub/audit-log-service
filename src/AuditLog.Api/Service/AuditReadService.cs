using AuditLog.Api.Data;
using AuditLog.Api.Hashing;
using AuditLog.Api.Helper;
using AuditLog.Api.Interfaces;
using AuditLog.Api.Model.Request;
using AuditLog.Api.Verification;

namespace AuditLog.Api.Service;

public class AuditReadService(IAuditReadRepository repository, IConfiguration config) : IAuditReadService
{
    public async Task<QueryResult> QueryAsync(AuditEventQuery query, CancellationToken ct = default)
    {
        var defaultPageSize = config.GetValue<int>("Limits:DefaultPageSize");
        var maxPageSize = config.GetValue<int>("Limits:MaxPageSize");
        var maxRangeDays = config.GetValue<int>("Limits:MaxQueryRangeDays");

        var errors = new List<string>();

        var page = query.Page ?? 1;
        if (page < 1) errors.Add("page must be 1 or more.");
        if (query.PageSize is < 1) errors.Add("pageSize must be 1 or more.");

        var descending = false;
        if (query.Order is not null)
        {
            if (query.Order.Equals("desc", StringComparison.OrdinalIgnoreCase)) descending = true;
            else if (!query.Order.Equals("asc", StringComparison.OrdinalIgnoreCase))
                errors.Add("order must be asc or desc.");
        }

        var from = ToUtc(query.From);
        var to = ToUtc(query.To);
        if (from is not null && to is not null)
        {
            if (from > to)
                errors.Add("from must not be after to.");
            else if (to - from > TimeSpan.FromDays(maxRangeDays))
                errors.Add($"The time range must not be longer than {maxRangeDays} days.");
        }

        // A larger request is capped at the maximum.
        var pageSize = Math.Min(query.PageSize ?? defaultPageSize, maxPageSize);

        if (page >= 1 && (long)(page - 1) * pageSize > int.MaxValue)
            errors.Add("page is too large.");

        if (errors.Count > 0)
            return new QueryResult(QueryOutcome.Invalid, null, page, pageSize, errors);

        var filter = new AuditEventFilter(
    query.ActorId, query.ResourceType, query.ResourceId, query.EventType, from, to,
    query.IncludeArchived ?? false);

        var items = await repository.QueryAsync(filter, descending, (page - 1) * pageSize, pageSize, ct);
        return new QueryResult(QueryOutcome.Ok, items, page, pageSize);
    }

    public async Task<VerifyResult> VerifyAsync(CancellationToken ct = default)
    {
        var chainKey = config[CommonConstants.ChainKeySetting];
        if (string.IsNullOrEmpty(chainKey))
            throw new InvalidOperationException($"{CommonConstants.ChainKeySetting} is not configured.");

        var batchSize = Math.Max(1, config.GetValue<int?>("Limits:VerifyBatchSize") ?? 1000);

        // Records added while the check runs are not part of it, so they cannot cause a false result.
        var tip = await repository.GetTipAsync(ct);

        long checkedCount = 0;
        if (tip.LastSequence is long last)
        {
            long expectedSequence = 1;
            var expectedPreviousHash = CommonConstants.Genesis;
            long after = 0;

            while (true)
            {
                var batch = await repository.GetBatchAsync(after, last, batchSize, ct);
                if (batch.Count == 0) break;

                foreach (var record in batch)
                {
                    var violation = ChainChecker.Check(chainKey, record, expectedSequence, expectedPreviousHash);
                    if (violation is not null)
                        return new VerifyResult(false, checkedCount, new VerifyViolation(record.Sequence, violation));

                    checkedCount++;
                    expectedSequence++;
                    expectedPreviousHash = record.RecordHash;   // carried into the next record and the next batch
                }

                after = batch[^1].Sequence;
            }
        }

        // The chain head must match the end of the chain. A missing last record, or a missing head, does not.
        var expectedHead = tip.LastSequence is long lastSequence
            ? EventHasher.HeadHash(chainKey, lastSequence)
            : null;
        if (tip.HeadHash != expectedHead)
            return new VerifyResult(false, checkedCount,
                new VerifyViolation(tip.LastSequence ?? 0, ViolationType.ChainHeadMismatch));

        return new VerifyResult(true, checkedCount, null);
    }

    // The database stores UTC. A time without a zone is taken as UTC, because guessing the
    // server's own zone would give different results on different machines.
    private static DateTime? ToUtc(DateTime? value) => value switch
    {
        null => null,
        { Kind: DateTimeKind.Utc } v => v,
        { Kind: DateTimeKind.Local } v => v.ToUniversalTime(),
        var v => DateTime.SpecifyKind(v.Value, DateTimeKind.Utc)
    };
}
