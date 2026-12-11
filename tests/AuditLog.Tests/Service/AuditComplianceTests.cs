using AuditLog.Api.Hashing;
using AuditLog.Api.Interface;
using AuditLog.Api.Interfaces;
using AuditLog.Api.Model.Request;
using AuditLog.Api.Model.Response;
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

namespace AuditLog.Tests.Service;

public class AuditComplianceTests : IClassFixture<PostgresFixture>
{
    private static readonly IConfiguration Config = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Limits:MaxPayloadBytes"] = "65536",
            ["Limits:DefaultPageSize"] = "50",
            ["Limits:MaxPageSize"] = "100",
            ["Limits:VerifyBatchSize"] = "2",
            ["Compliance:MaxRangeDays"] = "1095",
            ["Retention:Days"] = "365",
            ["Security:ChainKey"] = "test-chain-key"
        })
        .Build();

    private const string AccountPayload = """{"account":{"number":"1234567890"},"ip":"10.0.0.1"}""";

    private readonly PostgresFixture _pg;

    public AuditComplianceTests(PostgresFixture pg)
    {
        _pg = pg;
        _pg.ResetAsync().GetAwaiter().GetResult();   // every test starts with empty tables
    }

    private async Task<long> Write(string key, string actor, string resourceType, string resourceId,
        string eventType = "ACCOUNT_VIEWED", params string[] sensitive)
    {
        await using var db = _pg.NewDb();
        IAuditWriteService service = new AuditWriteService(new AuditRepository(db), Config);
        var result = await service.WriteAsync(key, new CreateAuditEventRequest
        {
            EventType = eventType,
            ActorId = actor,
            ResourceType = resourceType,
            ResourceId = resourceId,
            Payload = JsonSerializer.Deserialize<JsonElement>(AccountPayload),
            SensitiveFields = sensitive.ToList()
        });
        Assert.Equal(WriteOutcome.Created, result.Outcome);
        return result.Event!.Sequence;
    }

    // A wide range around today, so the records that were just written fall inside it.
    private static ComplianceAccessQuery Today() => new()
    {
        From = DateTime.UtcNow.AddDays(-1),
        To = DateTime.UtcNow.AddDays(1)
    };

    private async Task<ComplianceAccessReport> Report(string accountId, ComplianceAccessQuery? query = null)
    {
        await using var db = _pg.NewDb();
        IAuditComplianceService service = new AuditComplianceService(new AuditReadRepository(db), Config);
        var result = await service.GetAccessAsync(accountId, query ?? Today());
        Assert.Equal(ComplianceOutcome.Ok, result.Outcome);
        return result.Report!;
    }

    private async Task Archive(int daysFromNow)
    {
        await using var db = _pg.NewDb();
        IAuditRetentionService retention = new AuditRetentionService(
            new AuditRepository(db), Config, new FixedClock(DateTimeOffset.UtcNow.AddDays(daysFromNow)));
        await retention.RunAsync();
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    // ---- which events are access to the account ----

    [Fact]
    public async Task Only_the_events_on_this_account_are_in_the_report()
    {
        await Write("k1", "ravi", "CLIENT_ACCOUNT", "ACC-1");
        await Write("k2", "priya", "CLIENT_ACCOUNT", "ACC-2");
        await Write("k3", "ravi", "CLIENT_ACCOUNT", "ACC-1");

        var report = await Report("ACC-1");

        Assert.Equal(new long[] { 1, 3 }, report.Entries.Select(e => e.Sequence));
        Assert.All(report.Entries, e => Assert.Equal("ACC-1", e.ResourceId));
    }

    [Fact]
    public async Task A_resource_of_another_type_with_the_same_id_is_not_included()
    {
        await Write("k1", "ravi", "CLIENT_ACCOUNT", "ID-1");
        await Write("k2", "ravi", "USER", "ID-1");

        var report = await Report("ID-1");

        Assert.Equal(new long[] { 1 }, report.Entries.Select(e => e.Sequence));
    }

    [Fact]
    public async Task Every_event_type_on_the_account_counts()
    {
        await Write("k1", "ravi", "CLIENT_ACCOUNT", "ACC-1", "ACCOUNT_VIEWED");
        await Write("k2", "priya", "CLIENT_ACCOUNT", "ACC-1", "ACCOUNT_UPDATED");
        await Write("k3", "admin", "CLIENT_ACCOUNT", "ACC-1", "PERMISSION_GRANTED");

        var report = await Report("ACC-1");

        Assert.Equal(
            new[] { "ACCOUNT_VIEWED", "ACCOUNT_UPDATED", "PERMISSION_GRANTED" },
            report.Entries.Select(e => e.EventType));
    }

    [Fact]
    public async Task Entries_say_who_made_the_access_in_the_order_of_writing()
    {
        await Write("k1", "ravi", "CLIENT_ACCOUNT", "ACC-1");
        await Write("k2", "priya", "CLIENT_ACCOUNT", "ACC-1");

        var report = await Report("ACC-1");

        Assert.Equal(new[] { "ravi", "priya" }, report.Entries.Select(e => e.ActorId));
        Assert.True(report.Entries[0].CreatedAt <= report.Entries[1].CreatedAt);
    }

    [Fact]
    public async Task An_account_with_no_events_gives_an_empty_report()
    {
        await Write("k1", "ravi", "CLIENT_ACCOUNT", "ACC-1");

        Assert.Empty((await Report("NOPE")).Entries);
    }

    // ---- the period ----

    [Fact]
    public async Task Events_outside_the_period_are_not_in_the_report()
    {
        await Write("k1", "ravi", "CLIENT_ACCOUNT", "ACC-1");

        var past = await Report("ACC-1", new ComplianceAccessQuery
        {
            From = DateTime.UtcNow.AddDays(-30),
            To = DateTime.UtcNow.AddDays(-10)
        });
        var future = await Report("ACC-1", new ComplianceAccessQuery
        {
            From = DateTime.UtcNow.AddDays(10),
            To = DateTime.UtcNow.AddDays(30)
        });

        Assert.Empty(past.Entries);
        Assert.Empty(future.Entries);
    }

    [Fact]
    public async Task From_is_included_and_to_is_not()
    {
        await Write("k1", "ravi", "CLIENT_ACCOUNT", "ACC-1");
        await using var db = _pg.NewDb();
        var createdAt = (await db.AuditEvents.AsNoTracking().SingleAsync()).CreatedAt;

        var fromThatTime = await Report("ACC-1", new ComplianceAccessQuery { From = createdAt, To = createdAt.AddDays(1) });
        var toThatTime = await Report("ACC-1", new ComplianceAccessQuery { From = createdAt.AddDays(-1), To = createdAt });

        Assert.Single(fromThatTime.Entries);
        Assert.Empty(toThatTime.Entries);
    }

    // ---- archived and redacted records ----

    [Fact]
    public async Task Archived_records_are_in_the_report_with_their_archive_time()
    {
        await Write("k1", "ravi", "CLIENT_ACCOUNT", "ACC-1");
        await Archive(daysFromNow: 400);

        var report = await Report("ACC-1");

        var entry = Assert.Single(report.Entries);
        Assert.NotNull(entry.ArchivedAt);
    }

    [Fact]
    public async Task A_report_still_shows_the_record_after_its_value_is_redacted()
    {
        var sequence = await Write("k1", "ravi", "CLIENT_ACCOUNT", "ACC-1", "ACCOUNT_VIEWED", "account.number");

        await using (var db = _pg.NewDb())
        {
            IAuditRedactionService redaction = new AuditRedactionService(new AuditRepository(db), TimeProvider.System);
            await redaction.RedactAsync(new RedactRequest { Sequence = sequence, FieldPath = "account.number" });
        }

        var report = await Report("ACC-1");

        Assert.Equal(new[] { sequence }, report.Entries.Select(e => e.Sequence));
    }

    [Fact]
    public async Task The_report_never_holds_a_payload_or_a_sensitive_value()
    {
        await Write("k1", "ravi", "CLIENT_ACCOUNT", "ACC-1", "ACCOUNT_VIEWED", "account.number");

        var json = JsonSerializer.Serialize(await Report("ACC-1"), new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.DoesNotContain("1234567890", json);
        Assert.DoesNotContain("sha256:", json);
        Assert.DoesNotContain("payload", json, StringComparison.OrdinalIgnoreCase);
    }

    // ---- paging and reading only ----

    [Fact]
    public async Task Pages_follow_each_other_without_a_gap_or_a_repeat()
    {
        for (var i = 1; i <= 5; i++) await Write($"k{i}", "ravi", "CLIENT_ACCOUNT", "ACC-1");

        var first = await Report("ACC-1", Page(1, 2));
        var second = await Report("ACC-1", Page(2, 2));
        var third = await Report("ACC-1", Page(3, 2));
        var fourth = await Report("ACC-1", Page(4, 2));

        Assert.Equal(new long[] { 1, 2 }, first.Entries.Select(e => e.Sequence));
        Assert.Equal(new long[] { 3, 4 }, second.Entries.Select(e => e.Sequence));
        Assert.Equal(new long[] { 5 }, third.Entries.Select(e => e.Sequence));
        Assert.Empty(fourth.Entries);
    }

    private static ComplianceAccessQuery Page(int page, int pageSize)
    {
        var query = Today();
        query.Page = page;
        query.PageSize = pageSize;
        return query;
    }

    [Fact]
    public async Task A_report_changes_nothing_and_the_chain_stays_intact()
    {
        for (var i = 1; i <= 3; i++) await Write($"k{i}", "ravi", "CLIENT_ACCOUNT", "ACC-1");

        await Report("ACC-1");

        await using var db = _pg.NewDb();
        Assert.Equal(3, await db.AuditEvents.CountAsync());
        IAuditReadService read = new AuditReadService(new AuditReadRepository(db), Config);
        Assert.True((await read.VerifyAsync()).Intact);
    }
}