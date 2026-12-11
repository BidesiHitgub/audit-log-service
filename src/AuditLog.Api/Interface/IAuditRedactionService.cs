using AuditLog.Api.Model.Request;

namespace AuditLog.Api.Interfaces;

public enum RedactionOutcome { Redacted, AlreadyRedacted, NotFound, Invalid }

// Errors is set for Invalid.
public record RedactionResult(RedactionOutcome Outcome, IReadOnlyList<string>? Errors = null);

public interface IAuditRedactionService
{
    Task<RedactionResult> RedactAsync(RedactRequest request, CancellationToken ct = default);
}