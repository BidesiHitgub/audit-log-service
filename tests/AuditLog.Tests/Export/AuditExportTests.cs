using AuditLog.Api.Data;
using AuditLog.Api.Export;
using AuditLog.Api.Hashing;
using AuditLog.Api.Helper;
using AuditLog.Api.Interface;
using AuditLog.Api.Interfaces;
using AuditLog.Api.Model.Request;
using AuditLog.Api.Models.RequestModel;
using AuditLog.Api.Models.ResponseModel;
using AuditLog.Api.Repositories;
using AuditLog.Api.Service;
using AuditLog.Api.Services;
using AuditLog.Tests.Helper;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using System.Text.Json;
using Xunit;

namespace AuditLog.Tests.Export;

public class AuditExportTests : IClassFixture<PostgresFixture>
{
    private const string AccountPayload = """{"account":{"number":"1234567890"},"ip":"10.0.0.1"}""";
    private static readonly string Genesis = CommonConstants.Genesis;
    private static readonly DateTimeOffset Now = new(2030, 1, 2, 3, 4, 5, TimeSpan.Zero);
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly IConfiguration Config = Build(10000);

    private static IConfiguration Build(int? maxRecords)
    {
        var values = new Dictionary<string, string?>
        {
            ["Limits:MaxPayloadBytes"] = "65536",
            ["Limits:VerifyBatchSize"] = "2",
            ["Retention:Days"] = "365",
            ["Security:ChainKey"] = "test-chain-key"
        };
        if (maxRecords is not null) values["Export:MaxRecords"] = maxRecords.ToString();
        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    // A clock that shows a chosen time.
    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private readonly PostgresFixture _pg;

    public AuditExportTests(PostgresFixture pg)
    {
        _pg = pg;
        _pg.ResetAsync().GetAwaiter().GetResult();   // every test starts with empty tables
    }

    private async Task<AuditEvent> Write(string key, string actor, string resource,
        string payload = """{"ip":"10.0.0.1"}""", params string[] sensitive)
    {
        await using var db = _pg.NewDb();
        IAuditWriteService service = new AuditWriteService(new AuditRepository(db), Config);
        var result = await service.WriteAsync(key, new CreateAuditEventRequest
        {
            EventType = "USER_LOGIN",
            ActorId = actor,
            ResourceType = "CLIENT_ACCOUNT",
            ResourceId = resource,
            Payload = JsonSerializer.Deserialize<JsonElement>(payload),
            SensitiveFields = sensitive.ToList()
        });
        Assert.Equal(WriteOutcome.Created, result.Outcome);
        return result.Event!;
    }

    // Sequence 1 ravi ACC-1, 2 priya ACC-2, 3 ravi ACC-1, 4 priya ACC-1, 5 ravi ACC-2.
    private async Task SeedMixed()
    {
        await Write("k1", "ravi", "ACC-1");
        await Write("k2", "priya", "ACC-2");
        await Write("k3", "ravi", "ACC-1");
        await Write("k4", "priya", "ACC-1");
        await Write("k5", "ravi", "ACC-2");
    }

    private async Task<ExportResult> Export(string? resourceId, string? actorId, IConfiguration? config = null)
    {
        await using var db = _pg.NewDb();
        IAuditExportService service = new AuditExportService(
            new AuditReadRepository(db), config ?? Config, new FixedClock(Now));
        return await service.ExportAsync(new ExportQuery { ResourceId = resourceId, ActorId = actorId });
    }

    private async Task<ExportBundle> ExportOk(string? resourceId, string? actorId)
    {
        var result = await Export(resourceId, actorId);
        Assert.Equal(ExportOutcome.Ok, result.Outcome);
        return result.Bundle!;
    }

    private async Task<VerifyResult> Verify()
    {
        await using var db = _pg.NewDb();
        IAuditReadService service = new AuditReadService(new AuditReadRepository(db), Config);
        return await service.VerifyAsync();
    }

    // ---- the scope ----

    [Fact]
    public async Task Export_by_resource_gives_only_that_resource_in_sequence_order()
    {
        await SeedMixed();

        var bundle = await ExportOk("ACC-1", null);

        // Sequences 1, 3 and 4: the records of the other resource lie between them in the main chain.
        Assert.Equal(new long[] { 1, 3, 4 }, bundle.Records.Select(r => r.Sequence));
        Assert.All(bundle.Records, r => Assert.Equal("ACC-1", r.ResourceId));
        Assert.Equal(new ExportScope("resourceId", "ACC-1"), bundle.Scope);
        Assert.Equal(3, bundle.RecordCount);
        Assert.True(BundleVerifier.Verify(bundle).Valid);
    }

    [Fact]
    public async Task Export_by_actor_gives_only_that_actor_in_sequence_order()
    {
        await SeedMixed();

        var bundle = await ExportOk(null, "ravi");

        Assert.Equal(new long[] { 1, 3, 5 }, bundle.Records.Select(r => r.Sequence));
        Assert.All(bundle.Records, r => Assert.Equal("ravi", r.ActorId));
        Assert.Equal(new ExportScope("actorId", "ravi"), bundle.Scope);
        Assert.True(BundleVerifier.Verify(bundle).Valid);
    }

    [Fact]
    public async Task A_scope_with_no_records_gives_an_empty_bundle_that_is_valid()
    {
        await SeedMixed();

        var bundle = await ExportOk("NOPE", null);

        Assert.Equal(0, bundle.RecordCount);
        Assert.Empty(bundle.Records);
        Assert.Equal(ExportHasher.BundleHash(
            CommonConstants.ExportFormat, "resourceId", "NOPE", bundle.ExportedAt, 0, Genesis), bundle.BundleHash);
        Assert.True(BundleVerifier.Verify(bundle).Valid);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", "  ")]
    public async Task A_request_without_a_scope_is_invalid(string? resourceId, string? actorId)
    {
        var result = await Export(resourceId, actorId);

        Assert.Equal(ExportOutcome.Invalid, result.Outcome);
        Assert.Null(result.Bundle);
        Assert.Contains("Send resourceId or actorId.", result.Errors!);
    }

    [Fact]
    public async Task A_request_with_both_scopes_is_invalid()
    {
        var result = await Export("ACC-1", "ravi");

        Assert.Equal(ExportOutcome.Invalid, result.Outcome);
        Assert.Contains("Send only one of resourceId and actorId.", result.Errors!);
    }

    // ---- the hashes in the bundle ----

    [Fact]
    public async Task The_export_chain_starts_from_the_genesis_value_and_links_every_record()
    {
        await SeedMixed();

        var bundle = await ExportOk("ACC-1", null);

        var previous = Genesis;
        foreach (var r in bundle.Records)
        {
            Assert.Equal(
                ExportHasher.RecordHash(previous, r.Sequence, r.CreatedAt, r.ContentHash, r.PreviousHash, r.RecordHash),
                r.ExportHash);
            previous = r.ExportHash;
        }
        Assert.Equal(
            ExportHasher.BundleHash(bundle.Format, "resourceId", "ACC-1", bundle.ExportedAt, 3, previous),
            bundle.BundleHash);
    }

    [Fact]
    public async Task The_main_chain_hashes_are_carried_into_the_bundle_unchanged()
    {
        var first = await Write("k1", "ravi", "ACC-1");

        var record = (await ExportOk("ACC-1", null)).Records.Single();

        Assert.Equal(first.ContentHash, record.ContentHash);
        Assert.Equal(first.PreviousHash, record.PreviousHash);
        Assert.Equal(first.RecordHash, record.RecordHash);
    }

    [Fact]
    public async Task Created_at_is_written_in_the_format_that_is_hashed()
    {
        var written = await Write("k1", "ravi", "ACC-1");

        var record = (await ExportOk("ACC-1", null)).Records.Single();

        Assert.Equal(
            written.CreatedAt.ToString(CommonConstants.Timestamp, System.Globalization.CultureInfo.InvariantCulture),
            record.CreatedAt);
    }

    [Fact]
    public async Task The_time_of_the_export_comes_from_the_clock_and_has_six_digits()
    {
        await Write("k1", "ravi", "ACC-1");

        var bundle = await ExportOk("ACC-1", null);

        Assert.Equal("2030-01-02T03:04:05.000000Z", bundle.ExportedAt);
        Assert.Equal(CommonConstants.ExportFormat, bundle.Format);
    }

    // ---- archived and sensitive records ----

    [Fact]
    public async Task Archived_records_are_included_and_archiving_does_not_change_the_bundle()
    {
        await SeedMixed();
        var before = await ExportOk("ACC-1", null);

        await using (var db = _pg.NewDb())
        {
            IAuditRetentionService retention = new AuditRetentionService(
                new AuditRepository(db), Config, new FixedClock(DateTimeOffset.UtcNow.AddDays(400)));
            Assert.Equal(5, (await retention.RunAsync()).Archived);
        }

        var after = await ExportOk("ACC-1", null);

        Assert.Equal(3, after.RecordCount);
        Assert.Equal(before.BundleHash, after.BundleHash);
    }

    [Fact]
    public async Task A_sensitive_value_is_not_in_the_bundle_only_its_commitment()
    {
        await Write("k1", "ravi", "ACC-1", AccountPayload, "account.number");

        var json = JsonSerializer.Serialize(await ExportOk("ACC-1", null), Web);

        Assert.DoesNotContain("1234567890", json);
        Assert.Contains("sha256:", json);
    }

    [Fact]
    public async Task Redaction_does_not_change_the_bundle()
    {
        var written = await Write("k1", "ravi", "ACC-1", AccountPayload, "account.number");
        var before = await ExportOk("ACC-1", null);

        await using (var db = _pg.NewDb())
        {
            IAuditRedactionService redaction = new AuditRedactionService(new AuditRepository(db), TimeProvider.System);
            Assert.Equal(RedactionOutcome.Redacted,
                (await redaction.RedactAsync(new RedactRequest { Sequence = written.Sequence, FieldPath = "account.number" })).Outcome);
        }

        var after = await ExportOk("ACC-1", null);

        Assert.Equal(before.BundleHash, after.BundleHash);
        Assert.Equal(before.Records.Single().Payload.GetRawText(), after.Records.Single().Payload.GetRawText());
        Assert.True(BundleVerifier.Verify(after).Valid);
    }

    // ---- the limit ----

    [Fact]
    public async Task More_records_than_the_limit_are_refused()
    {
        for (var i = 1; i <= 3; i++) await Write($"k{i}", "ravi", "ACC-1");

        var result = await Export("ACC-1", null, Build(2));

        Assert.Equal(ExportOutcome.Invalid, result.Outcome);
        Assert.Contains(result.Errors!, e => e.Contains("More than 2 records match"));
    }

    [Fact]
    public async Task Exactly_as_many_records_as_the_limit_are_exported()
    {
        for (var i = 1; i <= 3; i++) await Write($"k{i}", "ravi", "ACC-1");

        var result = await Export("ACC-1", null, Build(3));

        Assert.Equal(ExportOutcome.Ok, result.Outcome);
        Assert.Equal(3, result.Bundle!.RecordCount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public async Task A_missing_or_invalid_limit_is_an_error(int? maxRecords) =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => Export("ACC-1", null, Build(maxRecords)));

    // ---- reading only ----

    [Fact]
    public async Task An_export_changes_nothing_in_the_database()
    {
        await SeedMixed();
        await using var before = _pg.NewDb();
        var headBefore = (await before.ChainHeads.AsNoTracking().SingleAsync()).Hash;

        await ExportOk("ACC-1", null);

        await using var after = _pg.NewDb();
        Assert.Equal(5, await after.AuditEvents.CountAsync());
        Assert.Equal(headBefore, (await after.ChainHeads.AsNoTracking().SingleAsync()).Hash);
        Assert.True((await Verify()).Intact);
    }

    // ---- what the receiver does: read the file and check it ----

    [Fact]
    public async Task A_bundle_that_is_written_to_json_and_read_back_is_valid()
    {
        await SeedMixed();
        await Write("k6", "ravi", "ACC-1", AccountPayload, "account.number");

        var json = JsonSerializer.Serialize(await ExportOk("ACC-1", null), Web);
        var received = JsonSerializer.Deserialize<ExportBundle>(json, Web)!;

        Assert.True(BundleVerifier.Verify(received).Valid);
    }

    [Fact]
    public async Task A_change_in_the_json_file_is_found_by_the_receiver()
    {
        await SeedMixed();

        var json = JsonSerializer.Serialize(await ExportOk("ACC-1", null), Web);
        const string original = "\"actorId\":\"ravi\"";
        var at = json.IndexOf(original, StringComparison.Ordinal);
        var tampered = json[..at] + "\"actorId\":\"hacker\"" + json[(at + original.Length)..];

        var check = BundleVerifier.Verify(JsonSerializer.Deserialize<ExportBundle>(tampered, Web)!);

        Assert.False(check.Valid);
        Assert.Equal(1, check.Sequence);
        Assert.Equal(BundleViolationType.ContentHashMismatch, check.Type);
    }

    [Fact]
    public async Task A_record_that_is_cut_out_of_the_json_file_is_found_by_the_receiver()
    {
        await SeedMixed();

        var bundle = await ExportOk("ACC-1", null);
        var records = bundle.Records.Where(r => r.Sequence != 3).ToList();
        var json = JsonSerializer.Serialize(bundle with { Records = records }, Web);

        var check = BundleVerifier.Verify(JsonSerializer.Deserialize<ExportBundle>(json, Web)!);

        Assert.False(check.Valid);
    }
}