using AuditLog.Api.Data;
using AuditLog.Api.Hashing;
using AuditLog.Api.Helper;
using AuditLog.Api.Interface;
using AuditLog.Api.Interfaces;
using AuditLog.Api.Model.Request;
using AuditLog.Api.Redaction;
using AuditLog.Api.Validation;

namespace AuditLog.Api.Service;

public class AuditWriteService(IAuditRepository repository, IConfiguration config) : IAuditWriteService
{
    public async Task<WriteResult> WriteAsync(
        string idempotencyKey, CreateAuditEventRequest request, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(idempotencyKey);

        var chainKey = config[CommonConstants.ChainKeySetting];
        if (string.IsNullOrEmpty(chainKey))
            throw new InvalidOperationException($"{CommonConstants.ChainKeySetting} is not configured.");

        // Business validation. The header check stays in the filter, because it is an HTTP concern.
        var errors = AuditEventRequestValidator.Validate(request, config.GetValue<int>("Limits:MaxPayloadBytes"));
        if (errors.Count > 0)
            return new WriteResult(WriteOutcome.Invalid, null, errors);

        // Sensitive fields: the payload keeps a commitment, and the real value goes to its own table.
        var realValues = (request.SensitiveFields ?? []).ToDictionary(
            path => path, path => SensitivePayload.ReadValue(request.Payload, path)!);
        var commitments = realValues.ToDictionary(
            kv => kv.Key, kv => EventHasher.Commitment(chainKey, idempotencyKey, kv.Key, kv.Value));

        var rawPayload = request.Payload.GetRawText();
        var payloadJson = commitments.Count == 0 ? rawPayload : SensitivePayload.Replace(rawPayload, commitments);

        // The hash is made from the payload with the commitments, so the chain never holds a real value.
        var contentHash = EventHasher.ContentHash(
            request.EventType!, request.ActorId!, request.ResourceType!, request.ResourceId!, payloadJson);

        await using var tx = await repository.BeginAppendAsync(ct);

        // A retry: the same key means the same event, as long as the content is the same.
        var existing = await repository.FindByIdempotencyKeyAsync(idempotencyKey, ct);
        if (existing is not null)
        {
            return existing.ContentHash == contentHash
                ? new WriteResult(WriteOutcome.Duplicate, existing)
                : new WriteResult(WriteOutcome.Conflict, null);
        }

        var last = await repository.GetLastAsync(ct);
        var sequence = (last?.Sequence ?? 0) + 1;
        var previousHash = last?.RecordHash ?? CommonConstants.Genesis;
        var createdAt = EventHasher.TruncateToMicroseconds(DateTime.UtcNow);
        var recordHash = EventHasher.RecordHash(chainKey, sequence, createdAt, contentHash, previousHash);

        var entity = new AuditEvent
        {
            Sequence = sequence,
            IdempotencyKey = idempotencyKey,
            EventType = request.EventType!,
            ActorId = request.ActorId!,
            ResourceType = request.ResourceType!,
            ResourceId = request.ResourceId!,
            Payload = CanonicalJson.Canonicalize(payloadJson),
            CreatedAt = createdAt,
            ContentHash = contentHash,
            PreviousHash = previousHash,
            RecordHash = recordHash
        };

        await repository.AddAsync(entity, ct);

        // The real values are stored in the same transaction, so a record never exists without them.
        await repository.AddSensitiveValuesAsync(
            realValues.Select(kv => new SensitiveValue
            {
                Sequence = sequence,
                FieldPath = kv.Key,
                Value = kv.Value
            }).ToList(), ct);

        // The bookmark is renewed in the same transaction and under the same lock as the record.
        await repository.SetHeadAsync(EventHasher.HeadHash(chainKey, sequence), ct);

        await tx.CommitAsync(ct);

        return new WriteResult(WriteOutcome.Created, entity);
    }
}