using AuditLog.Api.Hashing;
using AuditLog.Api.Helper;
using AuditLog.Api.Interface;
using AuditLog.Api.Model.Request;
using AuditLog.Api.Repositories;
using AuditLog.Api.Service;
using AuditLog.Tests.Helper;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;

namespace AuditLog.Tests.Service;

public class AuditWriteServiceTests: IClassFixture<PostgresFixture>
{
    private static readonly IConfiguration Config = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Limits:MaxPayloadBytes"] = "65536", ["Security:ChainKey"] = Key })
        .Build();

    private readonly PostgresFixture _pg;
    private const string Key = "test-chain-key";


    public AuditWriteServiceTests(PostgresFixture pg)
    {
        _pg = pg;
        _pg.ResetAsync().GetAwaiter().GetResult();   // every test starts with an empty table
    }

    private async Task<WriteResult> Write(string key, string actor = "ravi", string payload = """{"ip":"10.0.0.1"}""")
    {
        await using var db = _pg.NewDb();   // one DbContext per call, a DbContext is not thread-safe
        IAuditWriteService service = new AuditWriteService(new AuditRepository(db), Config);
        var request = new CreateAuditEventRequest
        {
            EventType = "USER_LOGIN",
            ActorId = actor,
            ResourceType = "CLIENT_ACCOUNT",
            ResourceId = "ACC-123",
            Payload = JsonSerializer.Deserialize<JsonElement>(payload)
        };
        return await service.WriteAsync(key, request);
    }

    // Walks all rows and checks sequence, link and recordHash, like the verify endpoint will.
    private async Task AssertChainIsValid()
    {
        await using var db = _pg.NewDb();
        var rows = await db.AuditEvents.AsNoTracking().OrderBy(e => e.Sequence).ToListAsync();

        long expected = 1;
        var previous = CommonConstants.Genesis;
        foreach (var r in rows)
        {
            Assert.Equal(expected++, r.Sequence);
            Assert.Equal(previous, r.PreviousHash);
            Assert.Equal(EventHasher.RecordHash(Key, r.Sequence, r.CreatedAt, r.ContentHash, r.PreviousHash), r.RecordHash);
            previous = r.RecordHash;
        }
    }

    [Fact]
    public async Task First_record_has_sequence_1_and_genesis_previous_hash()
    {
        var result = await Write("k1");

        Assert.Equal(WriteOutcome.Created, result.Outcome);
        Assert.Equal(1, result.Event!.Sequence);
        Assert.Equal(CommonConstants.Genesis, result.Event.PreviousHash);
    }

    [Fact]
    public async Task Second_record_links_to_the_first()
    {
        var first = (await Write("k1")).Event!;
        var second = (await Write("k2")).Event!;

        Assert.Equal(2, second.Sequence);
        Assert.Equal(first.RecordHash, second.PreviousHash);
        await AssertChainIsValid();
    }

    [Fact]
    public async Task Same_key_and_same_data_returns_the_original_record()
    {
        var first = await Write("k1");
        var again = await Write("k1");

        Assert.Equal(WriteOutcome.Duplicate, again.Outcome);
        Assert.Equal(first.Event!.Sequence, again.Event!.Sequence);

        await using var db = _pg.NewDb();
        Assert.Equal(1, await db.AuditEvents.CountAsync());
    }

    [Fact]
    public async Task Same_key_with_different_data_is_a_conflict()
    {
        await Write("k1", actor: "ravi");
        var other = await Write("k1", actor: "priya");

        Assert.Equal(WriteOutcome.Conflict, other.Outcome);
        Assert.Null(other.Event);

        await using var db = _pg.NewDb();
        Assert.Equal(1, await db.AuditEvents.CountAsync());
    }

    [Fact]
    public async Task Payload_key_order_does_not_make_a_retry_a_conflict()
    {
        await Write("k1", payload: """{"a":1,"b":2}""");
        var retry = await Write("k1", payload: """{"b":2,"a":1}""");

        Assert.Equal(WriteOutcome.Duplicate, retry.Outcome);
    }

    [Fact]
    public async Task Invalid_request_returns_Invalid_and_writes_nothing()
    {
        var result = await Write("k1", payload: "[1,2]");

        Assert.Equal(WriteOutcome.Invalid, result.Outcome);
        Assert.Contains("payload must be a JSON object.", result.Errors!);

        await using var db = _pg.NewDb();
        Assert.Equal(0, await db.AuditEvents.CountAsync());
    }

    [Fact]
    public async Task Fifty_parallel_writes_keep_one_unbroken_chain()
    {
        var results = await Task.WhenAll(
            Enumerable.Range(1, 50).Select(i => Write($"key-{i}")));

        Assert.All(results, r => Assert.Equal(WriteOutcome.Created, r.Outcome));

        await using var db = _pg.NewDb();
        Assert.Equal(50, await db.AuditEvents.CountAsync());
        await AssertChainIsValid();
    }

    [Fact]
    public async Task Parallel_writes_with_the_same_key_create_one_record()
    {
        var results = await Task.WhenAll(
            Enumerable.Range(1, 10).Select(_ => Write("same-key")));

        Assert.Equal(1, results.Count(r => r.Outcome == WriteOutcome.Created));
        Assert.Equal(9, results.Count(r => r.Outcome == WriteOutcome.Duplicate));

        await using var db = _pg.NewDb();
        Assert.Equal(1, await db.AuditEvents.CountAsync());
    }
    [Fact]
    public async Task Chain_head_follows_the_last_record_after_each_write()
    {
        for (var i = 1; i <= 3; i++)
        {
            await Write($"k{i}");
            await using var db = _pg.NewDb();
            var head = await db.ChainHeads.AsNoTracking().SingleAsync();
            Assert.Equal(EventHasher.HeadHash(Key, i), head.Hash);
        }
    }

    [Fact]
    public async Task A_retry_does_not_change_the_chain_head()
    {
        await Write("k1");
        await Write("k2");
        await using var db1 = _pg.NewDb();
        var before = (await db1.ChainHeads.AsNoTracking().SingleAsync()).Hash;

        await Write("k2");   // the same key again

        await using var db2 = _pg.NewDb();
        Assert.Equal(before, (await db2.ChainHeads.AsNoTracking().SingleAsync()).Hash);
    }

    [Fact]
    public async Task Parallel_writes_leave_the_head_at_the_last_sequence()
    {
        await Task.WhenAll(Enumerable.Range(1, 20).Select(i => Write($"key-{i}")));

        await using var db = _pg.NewDb();
        Assert.Equal(1, await db.ChainHeads.CountAsync());
        Assert.Equal(EventHasher.HeadHash(Key, 20), (await db.ChainHeads.AsNoTracking().SingleAsync()).Hash);
    }

    [Fact]
    public async Task Missing_chain_key_is_an_error_and_writes_nothing()
    {
        var noKey = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Limits:MaxPayloadBytes"] = "65536" })
            .Build();
        await using var db = _pg.NewDb();
        IAuditWriteService service = new AuditWriteService(new AuditRepository(db), noKey);
        var request = new CreateAuditEventRequest
        {
            EventType = "USER_LOGIN",
            ActorId = "ravi",
            ResourceType = "CLIENT_ACCOUNT",
            ResourceId = "ACC-123",
            Payload = JsonSerializer.Deserialize<JsonElement>("{}")
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.WriteAsync("k1", request));

        Assert.Equal(0, await db.AuditEvents.CountAsync());
    }

    // ---- sensitive fields ----

    private const string AccountPayload = """{"account":{"number":"1234567890"},"ip":"10.0.0.1"}""";

    private async Task<WriteResult> WriteSensitive(string key, string payload, params string[] paths)
    {
        await using var db = _pg.NewDb();   // one DbContext per call, a DbContext is not thread-safe
        IAuditWriteService service = new AuditWriteService(new AuditRepository(db), Config);
        return await service.WriteAsync(key, new CreateAuditEventRequest
        {
            EventType = "ACCOUNT_VIEWED",
            ActorId = "ravi",
            ResourceType = "CLIENT_ACCOUNT",
            ResourceId = "ACC-123",
            Payload = JsonSerializer.Deserialize<JsonElement>(payload),
            SensitiveFields = paths.ToList()
        });
    }

    [Fact]
    public async Task Payload_holds_a_commitment_and_the_real_value_is_stored_apart()
    {
        var result = await WriteSensitive("s1", AccountPayload, "account.number");

        Assert.Equal(WriteOutcome.Created, result.Outcome);
        var stored = result.Event!;
        Assert.DoesNotContain("1234567890", stored.Payload);

        using var doc = JsonDocument.Parse(stored.Payload);
        var number = doc.RootElement.GetProperty("account").GetProperty("number").GetString();
        Assert.Equal(EventHasher.Commitment(Key, "s1", "account.number", "1234567890"), number);

        await using var db = _pg.NewDb();
        var row = await db.SensitiveValues.AsNoTracking().SingleAsync();
        Assert.Equal(stored.Sequence, row.Sequence);
        Assert.Equal("account.number", row.FieldPath);
        Assert.Equal("1234567890", row.Value);
        Assert.Null(row.RedactedAt);
    }

    [Fact]
    public async Task Fields_that_are_not_sensitive_stay_plain()
    {
        var result = await WriteSensitive("s1", AccountPayload, "account.number");

        using var doc = JsonDocument.Parse(result.Event!.Payload);
        Assert.Equal("10.0.0.1", doc.RootElement.GetProperty("ip").GetString());
    }

    [Fact]
    public async Task Content_hash_is_made_from_the_payload_with_the_commitment()
    {
        var stored = (await WriteSensitive("s1", AccountPayload, "account.number")).Event!;

        Assert.Equal(
            EventHasher.ContentHash(stored.EventType, stored.ActorId, stored.ResourceType, stored.ResourceId, stored.Payload),
            stored.ContentHash);
    }

    [Fact]
    public async Task Chain_with_sensitive_fields_is_valid()
    {
        await WriteSensitive("s1", AccountPayload, "account.number");
        await WriteSensitive("s2", AccountPayload, "account.number");

        await AssertChainIsValid();
    }

    [Fact]
    public async Task Two_sensitive_fields_are_both_stored_apart()
    {
        var result = await WriteSensitive(
            "s1", """{"account":{"number":"1234567890"},"name":"Ravi"}""", "account.number", "name");

        Assert.DoesNotContain("1234567890", result.Event!.Payload);
        Assert.DoesNotContain("Ravi", result.Event.Payload);

        await using var db = _pg.NewDb();
        var rows = await db.SensitiveValues.AsNoTracking().OrderBy(v => v.FieldPath).ToListAsync();
        Assert.Equal(["account.number", "name"], rows.Select(r => r.FieldPath));
        Assert.Equal(["1234567890", "Ravi"], rows.Select(r => r.Value));
    }

    [Fact]
    public async Task A_write_without_sensitive_fields_stores_no_sensitive_values()
    {
        await Write("k1");

        await using var db = _pg.NewDb();
        Assert.Equal(0, await db.SensitiveValues.CountAsync());
    }

    [Fact]
    public async Task Same_value_in_two_events_gives_two_different_commitments()
    {
        var first = (await WriteSensitive("s1", AccountPayload, "account.number")).Event!;
        var second = (await WriteSensitive("s2", AccountPayload, "account.number")).Event!;

        Assert.NotEqual(first.Payload, second.Payload);
    }

    // ---- retry and conflict with sensitive fields ----

    [Fact]
    public async Task A_retry_with_sensitive_fields_returns_the_original_and_stores_one_value()
    {
        var first = await WriteSensitive("s1", AccountPayload, "account.number");
        var again = await WriteSensitive("s1", AccountPayload, "account.number");

        Assert.Equal(WriteOutcome.Duplicate, again.Outcome);
        Assert.Equal(first.Event!.Sequence, again.Event!.Sequence);

        await using var db = _pg.NewDb();
        Assert.Equal(1, await db.AuditEvents.CountAsync());
        Assert.Equal(1, await db.SensitiveValues.CountAsync());
    }

    [Fact]
    public async Task The_same_key_with_another_real_value_is_a_conflict()
    {
        await WriteSensitive("s1", AccountPayload, "account.number");

        var other = await WriteSensitive(
            "s1", """{"account":{"number":"9999999999"},"ip":"10.0.0.1"}""", "account.number");

        Assert.Equal(WriteOutcome.Conflict, other.Outcome);

        await using var db = _pg.NewDb();
        Assert.Equal(1, await db.AuditEvents.CountAsync());
        Assert.Equal("1234567890", (await db.SensitiveValues.AsNoTracking().SingleAsync()).Value);
    }

    [Fact]
    public async Task A_retry_after_redaction_does_not_bring_the_value_back()
    {
        await WriteSensitive("s1", AccountPayload, "account.number");
        await using (var db = _pg.NewDb())
            await db.Database.ExecuteSqlAsync($"UPDATE sensitive_values SET value = NULL, redacted_at = now()");

        var again = await WriteSensitive("s1", AccountPayload, "account.number");

        Assert.Equal(WriteOutcome.Duplicate, again.Outcome);
        await using var check = _pg.NewDb();
        var row = await check.SensitiveValues.AsNoTracking().SingleAsync();
        Assert.Null(row.Value);
        Assert.NotNull(row.RedactedAt);
    }

    // ---- invalid requests and parallel writes ----

    [Fact]
    public async Task A_sensitive_path_that_is_not_in_the_payload_is_invalid_and_writes_nothing()
    {
        var result = await WriteSensitive("s1", """{"ip":"10.0.0.1"}""", "account.number");

        Assert.Equal(WriteOutcome.Invalid, result.Outcome);

        await using var db = _pg.NewDb();
        Assert.Equal(0, await db.AuditEvents.CountAsync());
        Assert.Equal(0, await db.SensitiveValues.CountAsync());
    }

    [Fact]
    public async Task Parallel_writes_with_sensitive_fields_keep_the_chain_and_store_every_value()
    {
        var results = await Task.WhenAll(
            Enumerable.Range(1, 20).Select(i => WriteSensitive($"p{i}", AccountPayload, "account.number")));

        Assert.All(results, r => Assert.Equal(WriteOutcome.Created, r.Outcome));

        await using var db = _pg.NewDb();
        Assert.Equal(20, await db.SensitiveValues.CountAsync());
        await AssertChainIsValid();
    }
}
