using AuditLog.Api.Interface;
using AuditLog.Api.Interfaces;
using AuditLog.Api.Model.Request;

namespace AuditLog.Api.Service;

public class AuditRedactionService(IAuditRepository repository, TimeProvider clock) : IAuditRedactionService
{
    public async Task<RedactionResult> RedactAsync(RedactRequest request, CancellationToken ct = default)
    {
        var errors = new List<string>();
        if (request.Sequence is null or < 1) errors.Add("sequence is required.");
        if (string.IsNullOrWhiteSpace(request.FieldPath)) errors.Add("fieldPath is required.");
        if (errors.Count > 0)
            return new RedactionResult(RedactionOutcome.Invalid, errors);

        var sequence = request.Sequence!.Value;
        var fieldPath = request.FieldPath!;

        // Only the real value is removed. The record, its payload and its hashes are not touched,
        // so verification does not notice, and the chain lock is not needed.
        var changed = await repository.RedactSensitiveValueAsync(
            sequence, fieldPath, clock.GetUtcNow().UtcDateTime, ct);
        if (changed > 0)
            return new RedactionResult(RedactionOutcome.Redacted);

        return await repository.SensitiveValueExistsAsync(sequence, fieldPath, ct)
            ? new RedactionResult(RedactionOutcome.AlreadyRedacted)
            : new RedactionResult(RedactionOutcome.NotFound);
    }
}