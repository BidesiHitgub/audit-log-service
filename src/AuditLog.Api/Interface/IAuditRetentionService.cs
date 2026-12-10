namespace AuditLog.Api.Interface;

public record RetentionResult(int Archived, DateTime CutoffUtc);

public interface IAuditRetentionService
{
    // Archives the records that are older than the configured window.
    Task<RetentionResult> RunAsync(CancellationToken ct = default);
}