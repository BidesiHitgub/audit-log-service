using AuditLog.Api.Interface;

namespace AuditLog.Api.Services;

public class AuditRetentionService(IAuditRepository repository, IConfiguration config, TimeProvider clock)
    : IAuditRetentionService
{
    public async Task<RetentionResult> RunAsync(CancellationToken ct = default)
    {
        var days = config.GetValue<int?>("Retention:Days");
        if (days is null or < 1)
            throw new InvalidOperationException("Retention:Days must be 1 or more.");

        var now = clock.GetUtcNow().UtcDateTime;
        var cutoff = now.AddDays(-days.Value);

        var archived = await repository.ArchiveOlderThanAsync(cutoff, now, ct);
        return new RetentionResult(archived, cutoff);
    }
}