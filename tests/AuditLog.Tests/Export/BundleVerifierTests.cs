using AuditLog.Api.Export;
using AuditLog.Api.Hashing;
using AuditLog.Api.Helper;
using AuditLog.Api.Models.ResponseModel;
using System.Text.Json;
using Xunit;

namespace AuditLog.Tests.Export;

public class BundleVerifierTests
{
    private const string Key = "test-chain-key";
    private const string Exported = "2026-12-11T10:00:00.000000Z";
    private static readonly string Genesis = CommonConstants.Genesis;

    private static JsonElement Json(string json) => JsonSerializer.Deserialize<JsonElement>(json);

    // Builds a bundle of the given records the way the service does, so that every hash is correct.
    private static ExportBundle MakeBundle(string scopeType, string scopeValue, params (long Sequence, string Actor, string Resource)[] items)
    {
        var records = new List<ExportRecord>();
        var previousExportHash = Genesis;
        var previousRecordHash = Genesis;

        foreach (var (sequence, actor, resource) in items)
        {
            var payload = """{"ip":"10.0.0.1"}""";
            var createdAt = $"2026-12-10T10:0{sequence}:00.000000Z";
            var contentHash = EventHasher.ContentHash("USER_LOGIN", actor, "CLIENT_ACCOUNT", resource, payload);
            var recordHash = EventHasher.RecordHash(
                Key, sequence, new DateTime(2026, 12, 10, 10, (int)sequence, 0, DateTimeKind.Utc), contentHash, previousRecordHash);
            var exportHash = ExportHasher.RecordHash(
                previousExportHash, sequence, createdAt, contentHash, previousRecordHash, recordHash);

            records.Add(new ExportRecord(
                sequence, "USER_LOGIN", actor, "CLIENT_ACCOUNT", resource, Json(payload),
                createdAt, contentHash, previousRecordHash, recordHash, exportHash));

            previousExportHash = exportHash;
            previousRecordHash = recordHash;
        }

        var bundleHash = ExportHasher.BundleHash(
            CommonConstants.ExportFormat, scopeType, scopeValue, Exported, records.Count, previousExportHash);

        return new ExportBundle(
            CommonConstants.ExportFormat, Exported, new ExportScope(scopeType, scopeValue),
            records.Count, records, bundleHash);
    }

    private static ExportBundle ThreeRecords() =>
        MakeBundle("resourceId", "ACC-1", (1, "ravi", "ACC-1"), (3, "priya", "ACC-1"), (5, "ravi", "ACC-1"));

    // Changes one record of a bundle and leaves everything else as it was.
    private static ExportBundle WithRecord(ExportBundle bundle, int index, Func<ExportRecord, ExportRecord> change)
    {
        var records = bundle.Records.ToList();
        records[index] = change(records[index]);
        return bundle with { Records = records };
    }

    private static void AssertViolation(BundleCheck check, long? sequence, string type)
    {
        Assert.False(check.Valid);
        Assert.Equal(sequence, check.Sequence);
        Assert.Equal(type, check.Type);
    }

    // ---- valid bundles ----

    [Fact]
    public void A_bundle_that_was_not_touched_is_valid()
    {
        var check = BundleVerifier.Verify(ThreeRecords());

        Assert.True(check.Valid);
        Assert.Null(check.Sequence);
        Assert.Null(check.Type);
    }

    [Fact]
    public void An_empty_bundle_is_valid() =>
        Assert.True(BundleVerifier.Verify(MakeBundle("actorId", "nobody")).Valid);

    [Fact]
    public void A_bundle_of_one_actor_is_valid() =>
        Assert.True(BundleVerifier.Verify(
            MakeBundle("actorId", "ravi", (1, "ravi", "ACC-1"), (2, "ravi", "ACC-2"))).Valid);

    [Fact]
    public void Records_do_not_need_to_follow_each_other_in_the_main_chain() =>
        // The sequences are 1, 3 and 5: the records of other resources lie between them.
        Assert.True(BundleVerifier.Verify(ThreeRecords()).Valid);

    // ---- a changed record ----

    [Fact]
    public void A_changed_actor_is_found_as_a_content_mismatch()
    {
        var bundle = WithRecord(ThreeRecords(), 1, r => r with { ActorId = "hacker" });

        AssertViolation(BundleVerifier.Verify(bundle), 3, BundleViolationType.ContentHashMismatch);
    }

    [Fact]
    public void A_changed_payload_is_found_as_a_content_mismatch()
    {
        var bundle = WithRecord(ThreeRecords(), 0, r => r with { Payload = Json("""{"ip":"6.6.6.6"}""") });

        AssertViolation(BundleVerifier.Verify(bundle), 1, BundleViolationType.ContentHashMismatch);
    }

    [Fact]
    public void A_payload_that_is_not_an_object_is_found()
    {
        var bundle = WithRecord(ThreeRecords(), 0, r => r with { Payload = Json("[1,2]") });

        AssertViolation(BundleVerifier.Verify(bundle), 1, BundleViolationType.ContentHashMismatch);
    }

    [Fact]
    public void A_changed_time_is_found_as_an_export_hash_mismatch()
    {
        var bundle = WithRecord(ThreeRecords(), 1, r => r with { CreatedAt = "2026-12-10T10:59:00.000000Z" });

        AssertViolation(BundleVerifier.Verify(bundle), 3, BundleViolationType.ExportHashMismatch);
    }

    [Fact]
    public void A_changed_record_hash_is_found_as_an_export_hash_mismatch()
    {
        var bundle = WithRecord(ThreeRecords(), 2, r => r with { RecordHash = new string('a', 64) });

        AssertViolation(BundleVerifier.Verify(bundle), 5, BundleViolationType.ExportHashMismatch);
    }

    [Fact]
    public void A_changed_previous_hash_is_found_as_an_export_hash_mismatch()
    {
        var bundle = WithRecord(ThreeRecords(), 2, r => r with { PreviousHash = new string('b', 64) });

        AssertViolation(BundleVerifier.Verify(bundle), 5, BundleViolationType.ExportHashMismatch);
    }

    [Fact]
    public void A_changed_export_hash_is_found()
    {
        var bundle = WithRecord(ThreeRecords(), 1, r => r with { ExportHash = new string('c', 64) });

        AssertViolation(BundleVerifier.Verify(bundle), 3, BundleViolationType.ExportHashMismatch);
    }

    [Fact]
    public void A_record_that_is_changed_and_rehashed_alone_breaks_the_next_record()
    {
        var bundle = ThreeRecords();
        var changed = bundle.Records[1] with { ActorId = "hacker" };
        var contentHash = EventHasher.ContentHash(
            changed.EventType, changed.ActorId, changed.ResourceType, changed.ResourceId, changed.Payload.GetRawText());
        changed = changed with { ContentHash = contentHash };
        changed = changed with
        {
            ExportHash = ExportHasher.RecordHash(
                bundle.Records[0].ExportHash, changed.Sequence, changed.CreatedAt,
                changed.ContentHash, changed.PreviousHash, changed.RecordHash)
        };

        var tampered = WithRecord(bundle, 1, _ => changed);

        // Record 3 now looks valid on its own, but record 5 was chained to its old export hash.
        AssertViolation(BundleVerifier.Verify(tampered), 5, BundleViolationType.ExportHashMismatch);
    }

    // ---- a removed, added or reordered record ----

    [Fact]
    public void A_removed_record_in_the_middle_is_found()
    {
        var bundle = ThreeRecords();
        var records = bundle.Records.ToList();
        records.RemoveAt(1);

        AssertViolation(BundleVerifier.Verify(bundle with { Records = records }),
            5, BundleViolationType.ExportHashMismatch);
    }

    [Fact]
    public void A_removed_first_record_is_found()
    {
        var bundle = ThreeRecords();
        var records = bundle.Records.ToList();
        records.RemoveAt(0);

        AssertViolation(BundleVerifier.Verify(bundle with { Records = records }),
            3, BundleViolationType.ExportHashMismatch);
    }

    [Fact]
    public void A_removed_last_record_is_found_by_the_bundle_hash()
    {
        var bundle = ThreeRecords();
        var records = bundle.Records.ToList();
        records.RemoveAt(2);

        // The count in the bundle still says three.
        AssertViolation(BundleVerifier.Verify(bundle with { Records = records }),
            null, BundleViolationType.RecordCountMismatch);
    }

    [Fact]
    public void A_removed_last_record_with_a_matching_count_is_found_by_the_bundle_hash()
    {
        var bundle = ThreeRecords();
        var records = bundle.Records.ToList();
        records.RemoveAt(2);

        AssertViolation(BundleVerifier.Verify(bundle with { Records = records, RecordCount = 2 }),
            null, BundleViolationType.BundleHashMismatch);
    }

    [Fact]
    public void Records_in_another_order_are_found()
    {
        var bundle = ThreeRecords();
        var records = bundle.Records.ToList();
        (records[0], records[1]) = (records[1], records[0]);

        // Record 3 comes first now, but its export hash was made with record 1 before it.
        AssertViolation(BundleVerifier.Verify(bundle with { Records = records }),
            3, BundleViolationType.ExportHashMismatch);
    }

    [Fact]
    public void A_record_that_is_listed_twice_is_found()
    {
        var bundle = ThreeRecords();
        var records = bundle.Records.ToList();
        records.Insert(1, records[0]);

        AssertViolation(BundleVerifier.Verify(bundle with { Records = records, RecordCount = 4 }),
            1, BundleViolationType.SequenceOrder);
    }

    // ---- the scope ----

    [Fact]
    public void A_record_of_another_resource_is_found()
    {
        var bundle = MakeBundle("resourceId", "ACC-1", (1, "ravi", "ACC-1"), (2, "ravi", "ACC-2"));

        AssertViolation(BundleVerifier.Verify(bundle), 2, BundleViolationType.ScopeMismatch);
    }

    [Fact]
    public void A_record_of_another_actor_is_found()
    {
        var bundle = MakeBundle("actorId", "ravi", (1, "ravi", "ACC-1"), (2, "priya", "ACC-1"));

        AssertViolation(BundleVerifier.Verify(bundle), 2, BundleViolationType.ScopeMismatch);
    }

    [Fact]
    public void An_unknown_scope_type_is_found()
    {
        var bundle = MakeBundle("eventType", "USER_LOGIN", (1, "ravi", "ACC-1"));

        AssertViolation(BundleVerifier.Verify(bundle), 1, BundleViolationType.ScopeMismatch);
    }

    // ---- the whole bundle ----

    [Fact]
    public void A_wrong_record_count_is_found() =>
        AssertViolation(BundleVerifier.Verify(ThreeRecords() with { RecordCount = 7 }),
            null, BundleViolationType.RecordCountMismatch);

    [Fact]
    public void A_changed_bundle_hash_is_found() =>
        AssertViolation(BundleVerifier.Verify(ThreeRecords() with { BundleHash = new string('d', 64) }),
            null, BundleViolationType.BundleHashMismatch);

    [Fact]
    public void A_changed_export_time_is_found() =>
        AssertViolation(BundleVerifier.Verify(ThreeRecords() with { ExportedAt = "2030-01-01T00:00:00.000000Z" }),
            null, BundleViolationType.BundleHashMismatch);

    [Fact]
    public void A_changed_scope_value_is_found()
    {
        // Every record is also changed to fit the new scope, so only the bundle hash can show it.
        var bundle = ThreeRecords();
        var records = bundle.Records.Select(r => r with { ResourceId = "ACC-9" }).ToList();

        // The records no longer match their own content hash.
        AssertViolation(BundleVerifier.Verify(bundle with { Records = records, Scope = new ExportScope("resourceId", "ACC-9") }),
            1, BundleViolationType.ContentHashMismatch);
    }

    [Fact]
    public void An_unknown_format_is_found() =>
        AssertViolation(BundleVerifier.Verify(ThreeRecords() with { Format = "audit-export-v2" }),
            null, BundleViolationType.UnsupportedFormat);

    // ---- known limitations ----

    [Fact]
    public void Known_limitation_a_bundle_that_is_rebuilt_completely_looks_valid()
    {
        // Someone who changes a record and recomputes the content hash, the export hashes and the bundle hash
        // makes a bundle that passes. The check uses plain SHA-256 and no signature, so it cannot tell.
        var rebuilt = MakeBundle("resourceId", "ACC-1", (1, "hacker", "ACC-1"), (3, "priya", "ACC-1"), (5, "ravi", "ACC-1"));

        Assert.True(BundleVerifier.Verify(rebuilt).Valid);
    }

    [Fact]
    public void Known_limitation_the_check_cannot_see_a_record_that_the_server_left_out()
    {
        // A bundle with fewer records, built by the exporter itself, is valid. The receiver cannot know
        // that sequence 3 existed and belonged to the scope.
        var bundle = MakeBundle("resourceId", "ACC-1", (1, "ravi", "ACC-1"), (5, "ravi", "ACC-1"));

        Assert.True(BundleVerifier.Verify(bundle).Valid);
    }
}