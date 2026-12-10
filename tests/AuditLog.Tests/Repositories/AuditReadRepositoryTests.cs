using AuditLog.Api.Data;
using AuditLog.Api.Interface;
using AuditLog.Api.Model.Request;
using AuditLog.Api.Repositories;
using AuditLog.Api.Service;
using AuditLog.Tests.Helper;
using Microsoft.Extensions.Configuration;
using System.Text.Json;
using Xunit;
using static Org.BouncyCastle.Math.EC.ECCurve;


namespace AuditLog.Tests.Repositories;

public class AuditReadRepositoryTests : IClassFixture<PostgresFixture>
{
    private static readonly IConfiguration Config = new ConfigurationBuilder()
    .AddInMemoryCollection(new Dictionary<string, string?>
    {
        ["Limits:MaxPayloadBytes"] = "65536",
        ["Security:ChainKey"] = "test-chain-key"
    })
    .Build();

    private static readonly AuditEventFilter NoFilter = new(null, null, null, null, null, null);

    private readonly PostgresFixture _pg;

    public AuditReadRepositoryTests(PostgresFixture pg)
    {
        _pg = pg;
        _pg.ResetAsync().GetAwaiter().GetResult();   // every test starts with an empty table
    }

    // Records are created through the write service, so they carry real hashes and sequences.
    private async Task<AuditEvent> Seed(string key, string actor = "ravi",
        string resourceType = "CLIENT_ACCOUNT", string resourceId = "ACC-1", string eventType = "USER_LOGIN")
    {
        await using var db = _pg.NewDb();
        IAuditWriteService service = new AuditWriteService(new AuditRepository(db), Config);
        var result = await service.WriteAsync(key, new CreateAuditEventRequest
        {
            EventType = eventType,
            ActorId = actor,
            ResourceType = resourceType,
            ResourceId = resourceId,
            Payload = JsonSerializer.Deserialize<JsonElement>("{}")
        });
        return result.Event!;
    }

    private async Task<IReadOnlyList<AuditEvent>> Query(
        AuditEventFilter filter, bool descending = false, int skip = 0, int take = 50)
    {
        await using var db = _pg.NewDb();
        return await new AuditReadRepository(db).QueryAsync(filter, descending, skip, take);
    }

    [Fact]
    public async Task No_filter_returns_everything_in_ascending_order()
    {
        await Seed("k1");
        await Seed("k2");
        await Seed("k3");

        var rows = await Query(NoFilter);

        Assert.Equal([1L, 2L, 3L], rows.Select(r => r.Sequence));
    }

    [Fact]
    public async Task Descending_returns_the_newest_first()
    {
        await Seed("k1");
        await Seed("k2");
        await Seed("k3");

        var rows = await Query(NoFilter, descending: true);

        Assert.Equal([3L, 2L, 1L], rows.Select(r => r.Sequence));
    }

    [Fact]
    public async Task Filter_by_actor()
    {
        await Seed("k1", actor: "ravi");
        await Seed("k2", actor: "priya");
        await Seed("k3", actor: "ravi");

        var rows = await Query(NoFilter with { ActorId = "ravi" });

        Assert.Equal([1L, 3L], rows.Select(r => r.Sequence));
    }

    [Fact]
    public async Task Filter_by_resource_type_and_id_together()
    {
        await Seed("k1", resourceType: "CLIENT_ACCOUNT", resourceId: "ACC-1");
        await Seed("k2", resourceType: "CLIENT_ACCOUNT", resourceId: "ACC-2");
        await Seed("k3", resourceType: "USER", resourceId: "ACC-1");

        var rows = await Query(NoFilter with { ResourceType = "CLIENT_ACCOUNT", ResourceId = "ACC-1" });

        Assert.Equal([1L], rows.Select(r => r.Sequence));
    }

    [Fact]
    public async Task Filter_by_event_type()
    {
        await Seed("k1", eventType: "USER_LOGIN");
        await Seed("k2", eventType: "RECORD_UPDATED");

        var rows = await Query(NoFilter with { EventType = "RECORD_UPDATED" });

        Assert.Equal([2L], rows.Select(r => r.Sequence));
    }

    [Fact]
    public async Task Filters_can_be_combined()
    {
        await Seed("k1", actor: "ravi", eventType: "USER_LOGIN");
        await Seed("k2", actor: "ravi", eventType: "RECORD_UPDATED");
        await Seed("k3", actor: "priya", eventType: "RECORD_UPDATED");

        var rows = await Query(NoFilter with { ActorId = "ravi", EventType = "RECORD_UPDATED" });

        Assert.Equal([2L], rows.Select(r => r.Sequence));
    }

    [Fact]
    public async Task Skip_and_take_give_the_pages()
    {
        for (var i = 1; i <= 5; i++) await Seed($"k{i}");

        Assert.Equal([1L, 2L], (await Query(NoFilter, skip: 0, take: 2)).Select(r => r.Sequence));
        Assert.Equal([3L, 4L], (await Query(NoFilter, skip: 2, take: 2)).Select(r => r.Sequence));
        Assert.Equal([5L], (await Query(NoFilter, skip: 4, take: 2)).Select(r => r.Sequence));
        Assert.Empty(await Query(NoFilter, skip: 6, take: 2));
    }

    [Fact]
    public async Task From_is_inclusive_and_to_is_exclusive()
    {
        await Seed("k1");
        var second = await Seed("k2");
        await Seed("k3");

        var fromSecond = await Query(NoFilter with { FromUtc = second.CreatedAt });
        var beforeSecond = await Query(NoFilter with { ToUtc = second.CreatedAt });

        Assert.Equal([2L, 3L], fromSecond.Select(r => r.Sequence));
        Assert.Equal([1L], beforeSecond.Select(r => r.Sequence));
    }

    [Fact]
    public async Task No_match_returns_an_empty_list()
    {
        await Seed("k1");

        Assert.Empty(await Query(NoFilter with { ActorId = "nobody" }));
    }
}
