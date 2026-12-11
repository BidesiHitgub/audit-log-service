using AuditLog.Api.Data;
using AuditLog.Api.Hashing;
using AuditLog.Api.Helper;
using AuditLog.Api.Interface;
using AuditLog.Api.Interfaces;
using AuditLog.Api.Model.Request;
using AuditLog.Api.Model.Response;
using AuditLog.Api.Models.RequestModel;
using AuditLog.Api.Models.ResponseModel;

namespace AuditLog.Api.Service;

public class AuditComplianceService(IAuditReadRepository repository, IConfiguration config) : IAuditComplianceService
{
    public async Task<ComplianceResult> GetAccessAsync(
        string accountId, ComplianceAccessQuery query, CancellationToken ct = default)
    {
        var defaultPageSize = config.GetValue<int>("Limits:DefaultPageSize");
        var maxPageSize = config.GetValue<int>("Limits:MaxPageSize");
        var maxRangeDays = config.GetValue<int?>("Compliance:MaxRangeDays");
        if (maxRangeDays is null or < 1)
            throw new InvalidOperationException("Compliance:MaxRangeDays must be 1 or more.");

        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(accountId)) errors.Add("accountId is required.");
        if (query.From is null) errors.Add("from is required.");
        if (query.To is null) errors.Add("to is required.");

        var page = query.Page ?? 1;
        if (page < 1) errors.Add("page must be 1 or more.");
        if (query.PageSize is < 1) errors.Add("pageSize must be 1 or more.");

        // A larger request is capped at the maximum.
        var pageSize = Math.Min(query.PageSize ?? defaultPageSize, maxPageSize);

        DateTime from = default, to = default;
        if (query.From is not null && query.To is not null)
        {
            from = ToUtc(query.From.Value);
            to = ToUtc(query.To.Value);

            if (from > to)
                errors.Add("from must not be after to.");
            else if (to - from > TimeSpan.FromDays(maxRangeDays.Value))
                errors.Add($"The time range must not be longer than {maxRangeDays} days.");
        }

        if (page >= 1 && (long)(page - 1) * pageSize > int.MaxValue)
            errors.Add("page is too large.");

        if (errors.Count > 0)
            return new ComplianceResult(ComplianceOutcome.Invalid, null, errors);

        // Every event on this account counts as access, archived ones included, in the order they were written.
        var filter = new AuditEventFilter(
            ActorId: null,
            ResourceType: CommonConstants.ClientAccountResourceType,
            ResourceId: accountId,
            EventType: null,
            FromUtc: from,
            ToUtc: to,
            IncludeArchived: true);

        var rows = await repository.QueryAsync(filter, false, (page - 1) * pageSize, pageSize, ct);

        var entries = rows
            .Select(e => new ComplianceAccessEntry(e.Sequence, e.CreatedAt, e.ActorId, e.EventType, e.ResourceId, e.ArchivedAt))
            .ToList();

        return new ComplianceResult(
            ComplianceOutcome.Ok, new ComplianceAccessReport(accountId, from, to, page, pageSize, entries));
    }

    // The database stores UTC. A time without a zone is taken as UTC, because guessing the
    // server's own zone would give different results on different machines.
    private static DateTime ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}