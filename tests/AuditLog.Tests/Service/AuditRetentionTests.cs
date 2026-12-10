using AuditLog.Api.Interface;
using AuditLog.Api.Interfaces;
using AuditLog.Api.Model.Request;
using AuditLog.Api.Repositories;
using AuditLog.Api.Service;
using AuditLog.Api.Services;
using AuditLog.Tests.Helper;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using System.Text.Json;
using Xunit;

namespace AuditLog.Tests.Service;

public class AuditRetentionTests : IClassFixture<PostgresFixture>
{
    private static readonly IConfiguration Config = Build(365);

    private static IConfiguration Build(int? retentionDays)
    {
        var values = new Dictionary<string, string?>
        {
            ["Limits:MaxPayloadBytes"] = "65536",
            ["Limits:DefaultPageSize"] = "50",
            ["Limits:MaxPageSize"] = "100",
            ["Limits:MaxQueryRangeDays"] = "90",
            ["Limits:VerifyBatchSize"] = "2",
            ["Security:ChainKey"] = "test-chain-key"
        };
        if (retentionDays is not null) values["Retention:Days"] = retentionDays.ToString();
        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    // A clock that shows a chosen time, so records written now look old without touching their hashes.
    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private readonly PostgresFixture _pg;

    public AuditRetentionTests(PostgresFixture pg)
    {
        _pg = pg;
        _pg.ResetAsync().GetAwaiter().GetResult();   // every test starts with empty tables
    }

    private async Task<WriteResult> Write(string key)
    {
        await using var db = _pg.NewDb();
        IAuditWriteService write = new AuditWriteService(new AuditRepository(db), Config);
        return await write.WriteAsync(key, new CreateAuditEventRequest
        {
            EventType = "USER_LOGIN",
            ActorId = "ravi",
            ResourceType = "CLIENT_ACCOUNT",
            ResourceId = "ACC-1",
            Payload = JsonSerializer.Deserialize<JsonElement>("""{"ip":"10.0.0.1"}""")
        });
    }

    private async Task Seed(int count)
    {
        for (var i = 1; i <= count; i++)
            Assert.Equal(WriteOutcome.Created, (await Write($"k{i}")).Outcome);
    }

    private async Task<RetentionResult> RunRetention(int daysFromNow, IConfiguration? config = null)
    {
        await using var db = _pg.NewDb();
        IAuditRetentionService service = new AuditRetentionService(
            new AuditRepository(db), config ?? Config, new FixedClock(DateTimeOffset.UtcNow.AddDays(daysFromNow)));
        return await service.RunAsync();
    }

    private async Task<VerifyResult> Verify()
    {
        await using var db = _pg.NewDb();
        IAuditReadService service = new AuditReadService(new AuditReadRepository(db), Config);
        return await service.VerifyAsync();
    }

    private async Task<long[]> QuerySequences(bool includeArchived)
    {
        await using var db = _pg.NewDb();
        IAuditReadService service = new AuditReadService(new AuditReadRepository(db), Config);
        var result = await service.QueryAsync(new AuditEventQuery { IncludeArchived = includeArchived });
        return result.Items!.Select(e => e.Sequence).ToArray();
    }

    private async Task<long[]> ArchivedSequences()
    {
        await using var db = _pg.NewDb();
        return await db.AuditEvents.AsNoTracking()
            .Where(e => e.ArchivedAt != null).OrderBy(e => e.Sequence).Select(e => e.Sequence).ToArrayAsync();
    }

    private async Task Sql(FormattableString sql)
    {
        await using var db = _pg.NewDb();
        await db.Database.ExecuteSqlAsync(sql);
    }

    [Fact]
    public async Task Records_older_than_the_window_are_archived_and_stay_in_the_table()
    {
        await Seed(2);

        var result = await RunRetention(daysFromNow: 400);

        Assert.Equal(2, result.Archived);
        Assert.Equal(new long[] { 1, 2 }, await ArchivedSequences());
        await using var db = _pg.NewDb();
        Assert.Equal(2, await db.AuditEvents.CountAsync());
    }

    [Fact]
    public async Task Records_inside_the_window_are_not_archived()
    {
        await Seed(2);

        var result = await RunRetention(daysFromNow: 10);

        Assert.Equal(0, result.Archived);
        Assert.Empty(await ArchivedSequences());
    }

    [Fact]
    public async Task A_second_run_archives_nothing_new()
    {
        await Seed(2);

        Assert.Equal(2, (await RunRetention(400)).Archived);
        Assert.Equal(0, (await RunRetention(400)).Archived);
    }

    [Fact]
    public async Task Verification_is_intact_after_archiving_across_several_batches()
    {
        await Seed(5);
        await RunRetention(400);

        var result = await Verify();

        Assert.True(result.Intact);
        Assert.Equal(5, result.RecordsChecked);
    }

    [Fact]
    public async Task A_record_written_after_archiving_links_to_the_last_one_and_the_chain_stays_intact()
    {
        await Seed(3);
        await RunRetention(400);

        var fourth = (await Write("k4")).Event!;

        await using var db = _pg.NewDb();
        var third = await db.AuditEvents.AsNoTracking().SingleAsync(e => e.Sequence == 3);
        Assert.Equal(third.RecordHash, fourth.PreviousHash);

        var result = await Verify();
        Assert.True(result.Intact);
        Assert.Equal(4, result.RecordsChecked);
    }

    [Fact]
    public async Task Queries_hide_archived_records_unless_asked()
    {
        await Seed(2);
        await RunRetention(400);
        await Write("k3");

        Assert.Equal(new long[] { 3 }, await QuerySequences(includeArchived: false));
        Assert.Equal(new long[] { 1, 2, 3 }, await QuerySequences(includeArchived: true));
    }

    [Fact]
    public async Task A_retry_of_an_archived_record_returns_the_original()
    {
        await Seed(1);
        await RunRetention(400);

        var again = await Write("k1");

        Assert.Equal(WriteOutcome.Duplicate, again.Outcome);
        Assert.Equal(1, again.Event!.Sequence);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public async Task A_missing_or_invalid_window_is_an_error(int? days) =>
        await Assert.ThrowsAsync<InvalidOperationException>(() => RunRetention(10, Build(days)));

    [Fact]
    public async Task Known_limitation_the_archive_flag_is_not_part_of_the_hash()
    {
        await Seed(3);
        await RunRetention(400);

        await Sql($"UPDATE audit_events SET archived_at = NULL");

        Assert.True((await Verify()).Intact);
    }
}