using AuditLog.Api.Data;
using AuditLog.Api.Interface;
using AuditLog.Api.Interfaces;
using AuditLog.Api.Model.Request;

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
            query.ActorId, query.ResourceType, query.ResourceId, query.EventType, from, to);

        var items = await repository.QueryAsync(filter, descending, (page - 1) * pageSize, pageSize, ct);
        return new QueryResult(QueryOutcome.Ok, items, page, pageSize);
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
