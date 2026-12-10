using AuditLog.Api.Data;
using AuditLog.Api.Hashing;

namespace AuditLog.Api.Verification;

public static class ChainChecker
{
    // Returns the type of the first problem found in a record, or null when the record is valid.
    // The order matters: the most basic problem (a missing record) is reported first.
    public static string? Check(string chainKey, AuditEvent record, long expectedSequence, string expectedPreviousHash)
    {
        if (record.Sequence != expectedSequence)
            return ViolationType.SequenceGap;

        if (record.PreviousHash != expectedPreviousHash)
            return ViolationType.PreviousHashMismatch;

        var contentHash = EventHasher.ContentHash(
            record.EventType, record.ActorId, record.ResourceType, record.ResourceId, record.Payload);
        if (record.ContentHash != contentHash)
            return ViolationType.ContentHashMismatch;

        var recordHash = EventHasher.RecordHash(
            chainKey, record.Sequence, record.CreatedAt, record.ContentHash, record.PreviousHash);
        if (record.RecordHash != recordHash)
            return ViolationType.RecordHashMismatch;

        return null;
    }
}