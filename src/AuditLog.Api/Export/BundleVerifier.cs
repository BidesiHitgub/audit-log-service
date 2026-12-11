using AuditLog.Api.Hashing;
using AuditLog.Api.Helper;
using AuditLog.Api.Models.ResponseModel;
using System.Text.Json;

namespace AuditLog.Api.Export;

public static class BundleViolationType
{
    public const string UnsupportedFormat = "UNSUPPORTED_FORMAT";
    public const string SequenceOrder = "SEQUENCE_ORDER";
    public const string ScopeMismatch = "SCOPE_MISMATCH";
    public const string ContentHashMismatch = "CONTENT_HASH_MISMATCH";
    public const string ExportHashMismatch = "EXPORT_HASH_MISMATCH";
    public const string RecordCountMismatch = "RECORD_COUNT_MISMATCH";
    public const string BundleHashMismatch = "BUNDLE_HASH_MISMATCH";
}

// Sequence is the record where the first problem was found, or null for a problem of the whole bundle.
public record BundleCheck(bool Valid, long? Sequence, string? Type);

public static class BundleVerifier
{
    // It uses plain SHA-256 only, so it needs no database and no secret key.
    public static BundleCheck Verify(ExportBundle bundle)
    {
        if (bundle.Format != CommonConstants.ExportFormat)
            return Fail(null, BundleViolationType.UnsupportedFormat);

        var previousExportHash = CommonConstants.Genesis;
        long previousSequence = 0;

        foreach (var record in bundle.Records)
        {
            if (record.Sequence <= previousSequence)
                return Fail(record.Sequence, BundleViolationType.SequenceOrder);
            previousSequence = record.Sequence;

            var inScope = bundle.Scope.Type switch
            {
                "resourceId" => record.ResourceId == bundle.Scope.Value,
                "actorId" => record.ActorId == bundle.Scope.Value,
                _ => false
            };
            if (!inScope)
                return Fail(record.Sequence, BundleViolationType.ScopeMismatch);

            if (record.Payload.ValueKind != JsonValueKind.Object)
                return Fail(record.Sequence, BundleViolationType.ContentHashMismatch);

            var contentHash = EventHasher.ContentHash(
                record.EventType, record.ActorId, record.ResourceType, record.ResourceId,
                record.Payload.GetRawText());
            if (contentHash != record.ContentHash)
                return Fail(record.Sequence, BundleViolationType.ContentHashMismatch);

            var exportHash = ExportHasher.RecordHash(
                previousExportHash, record.Sequence, record.CreatedAt,
                record.ContentHash, record.PreviousHash, record.RecordHash);
            if (exportHash != record.ExportHash)
                return Fail(record.Sequence, BundleViolationType.ExportHashMismatch);

            previousExportHash = exportHash;
        }

        if (bundle.RecordCount != bundle.Records.Count)
            return Fail(null, BundleViolationType.RecordCountMismatch);

        var bundleHash = ExportHasher.BundleHash(
            bundle.Format, bundle.Scope.Type, bundle.Scope.Value, bundle.ExportedAt,
            bundle.Records.Count, previousExportHash);
        if (bundleHash != bundle.BundleHash)
            return Fail(null, BundleViolationType.BundleHashMismatch);

        return new BundleCheck(true, null, null);
    }

    private static BundleCheck Fail(long? sequence, string type) => new(false, sequence, type);
}