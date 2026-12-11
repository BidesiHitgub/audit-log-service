using AuditLog.Api.Hashing;
using AuditLog.Api.Helper;
using AuditLog.Api.Interface;
using AuditLog.Api.Interfaces;
using AuditLog.Api.Models.RequestModel;
using AuditLog.Api.Models.ResponseModel;
using System.Globalization;
using System.Text.Json;

namespace AuditLog.Api.Service;

public class AuditExportService(IAuditReadRepository repository, IConfiguration config, TimeProvider clock)
    : IAuditExportService
{
    public async Task<ExportResult> ExportAsync(ExportQuery query, CancellationToken ct = default)
    {
        var maxRecords = config.GetValue<int?>("Export:MaxRecords");
        if (maxRecords is null or < 1)
            throw new InvalidOperationException("Export:MaxRecords must be 1 or more.");

        var resourceId = string.IsNullOrWhiteSpace(query.ResourceId) ? null : query.ResourceId;
        var actorId = string.IsNullOrWhiteSpace(query.ActorId) ? null : query.ActorId;

        if (resourceId is null && actorId is null)
            return Invalid("Send resourceId or actorId.");
        if (resourceId is not null && actorId is not null)
            return Invalid("Send only one of resourceId and actorId.");

        // One more than the limit is read, so that a result that is too large can be recognised.
        var rows = await repository.GetForExportAsync(resourceId, actorId, maxRecords.Value + 1, ct);
        if (rows.Count > maxRecords.Value)
            return Invalid($"More than {maxRecords.Value} records match. Narrow the request.");

        var scope = resourceId is not null
            ? new ExportScope("resourceId", resourceId)
            : new ExportScope("actorId", actorId!);

        var previousExportHash = CommonConstants.Genesis;
        var records = new List<ExportRecord>(rows.Count);
        foreach (var row in rows)
        {
            var createdAt = row.CreatedAt.ToString(CommonConstants.Timestamp, CultureInfo.InvariantCulture);
            var exportHash = ExportHasher.RecordHash(
                previousExportHash, row.Sequence, createdAt, row.ContentHash, row.PreviousHash, row.RecordHash);

            records.Add(new ExportRecord(
                row.Sequence, row.EventType, row.ActorId, row.ResourceType, row.ResourceId,
                JsonSerializer.Deserialize<JsonElement>(row.Payload),
                createdAt, row.ContentHash, row.PreviousHash, row.RecordHash, exportHash));

            previousExportHash = exportHash;
        }

        var exportedAt = EventHasher.TruncateToMicroseconds(clock.GetUtcNow().UtcDateTime)
            .ToString(CommonConstants.Timestamp, CultureInfo.InvariantCulture);

        var bundleHash = ExportHasher.BundleHash(
            CommonConstants.ExportFormat, scope.Type, scope.Value, exportedAt, records.Count, previousExportHash);

        var bundle = new ExportBundle(
            CommonConstants.ExportFormat, exportedAt, scope, records.Count, records, bundleHash);
        return new ExportResult(ExportOutcome.Ok, bundle);
    }

    private static ExportResult Invalid(string error) =>
        new(ExportOutcome.Invalid, null, [error]);
}