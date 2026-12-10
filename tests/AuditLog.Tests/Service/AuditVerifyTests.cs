using AuditLog.Api.Hashing;
using AuditLog.Api.Helper;
using AuditLog.Api.Interface;
using AuditLog.Api.Interfaces;
using AuditLog.Api.Model.Request;
using AuditLog.Api.Repositories;
using AuditLog.Api.Service;
using AuditLog.Api.Verification;
using AuditLog.Tests.Helper;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using System.Text.Json;
using Xunit;

namespace AuditLog.Tests.Service;

public class AuditVerifyTests : IClassFixture<PostgresFixture>
{
    private const string Key = "test-chain-key";
    private const string AttackerGuess = "attacker-guess";   // someone who does not know the secret key

    private readonly PostgresFixture _pg;

    public AuditVerifyTests(PostgresFixture pg)
    {
        _pg = pg;
        _pg.ResetAsync().GetAwaiter().GetResult();   // every test starts with empty tables
    }

    private static IConfiguration ConfigWith(int verifyBatchSize) => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Limits:MaxPayloadBytes"] = "65536",
            ["Limits:VerifyBatchSize"] = verifyBatchSize.ToString(),
            ["Security:ChainKey"] = Key
        })
        .Build();

    private async Task WriteOne(string key)
    {
        await using var db = _pg.NewDb();
        IAuditWriteService write = new AuditWriteService(new AuditRepository(db), ConfigWith(2));
        var result = await write.WriteAsync(key, new CreateAuditEventRequest
        {
            EventType = "USER_LOGIN",
            ActorId = "ravi",
            ResourceType = "CLIENT_ACCOUNT",
            ResourceId = "ACC-1",
            Payload = JsonSerializer.Deserialize<JsonElement>("""{"ip":"10.0.0.1"}""")
        });
        Assert.Equal(WriteOutcome.Created, result.Outcome);
    }

    private async Task Seed(int count)
    {
        for (var i = 1; i <= count; i++) await WriteOne($"k{i}");
    }

    // A small batch size makes the walk cross several batches.
    private async Task<VerifyResult> Verify(int batchSize = 2)
    {
        await using var db = _pg.NewDb();
        IAuditReadService service = new AuditReadService(new AuditReadRepository(db), ConfigWith(batchSize));
        return await service.VerifyAsync();
    }

    private async Task Sql(FormattableString sql)
    {
        await using var db = _pg.NewDb();
        await db.Database.ExecuteSqlAsync(sql);
    }

    private async Task<string> ReadHead()
    {
        await using var db = _pg.NewDb();
        return (await db.ChainHeads.AsNoTracking().SingleAsync()).Hash;
    }

    // An attacker changes the actor of one record and recomputes only the hashes of that record.
    private async Task ChangeActorAndRehashOnlyThisRecord(long sequence, string key)
    {
        await using var db = _pg.NewDb();
        var r = await db.AuditEvents.SingleAsync(e => e.Sequence == sequence);
        r.ActorId = "hacker";
        r.ContentHash = EventHasher.ContentHash(r.EventType, r.ActorId, r.ResourceType, r.ResourceId, r.Payload);
        r.RecordHash = EventHasher.RecordHash(key, r.Sequence, r.CreatedAt, r.ContentHash, r.PreviousHash);
        await db.SaveChangesAsync();
    }

    // An attacker, for example a database administrator, rewrites the whole chain from a record to the end.
    private async Task ChangeActorAndRehashFrom(long fromSequence, string key)
    {
        await using var db = _pg.NewDb();
        var rows = await db.AuditEvents.Where(e => e.Sequence >= fromSequence).OrderBy(e => e.Sequence).ToListAsync();
        var previous = fromSequence == 1
            ? CommonConstants.Genesis
            : (await db.AuditEvents.AsNoTracking().SingleAsync(e => e.Sequence == fromSequence - 1)).RecordHash;

        foreach (var r in rows)
        {
            if (r.Sequence == fromSequence) r.ActorId = "hacker";
            r.PreviousHash = previous;
            r.ContentHash = EventHasher.ContentHash(r.EventType, r.ActorId, r.ResourceType, r.ResourceId, r.Payload);
            r.RecordHash = EventHasher.RecordHash(key, r.Sequence, r.CreatedAt, r.ContentHash, r.PreviousHash);
            previous = r.RecordHash;
        }
        await db.SaveChangesAsync();
    }

    private static void AssertViolation(VerifyResult result, long sequence, string type, long recordsChecked)
    {
        Assert.False(result.Intact);
        Assert.Equal(sequence, result.FirstViolation!.Sequence);
        Assert.Equal(type, result.FirstViolation.Type);
        Assert.Equal(recordsChecked, result.RecordsChecked);
    }

    // ---- intact chains ----

    [Fact]
    public async Task Empty_chain_is_intact()
    {
        var result = await Verify();

        Assert.True(result.Intact);
        Assert.Equal(0, result.RecordsChecked);
        Assert.Null(result.FirstViolation);
    }

    [Fact]
    public async Task Untouched_chain_is_intact_across_several_batches()
    {
        await Seed(5);

        var result = await Verify(batchSize: 2);

        Assert.True(result.Intact);
        Assert.Equal(5, result.RecordsChecked);
    }

    [Fact]
    public async Task Chain_written_by_parallel_requests_is_intact()
    {
        await Task.WhenAll(Enumerable.Range(1, 30).Select(i => WriteOne($"p{i}")));

        var result = await Verify(batchSize: 7);

        Assert.True(result.Intact);
        Assert.Equal(30, result.RecordsChecked);
    }

    // ---- changes made directly in the database ----

    [Fact]
    public async Task Changed_actor_is_found_in_the_first_batch()
    {
        await Seed(5);
        await Sql($"UPDATE audit_events SET actor_id = 'hacker' WHERE sequence = {2L}");

        AssertViolation(await Verify(), 2, ViolationType.ContentHashMismatch, recordsChecked: 1);
    }

    [Fact]
    public async Task Changed_actor_is_found_in_a_later_batch()
    {
        await Seed(5);
        await Sql($"UPDATE audit_events SET actor_id = 'hacker' WHERE sequence = {4L}");

        AssertViolation(await Verify(batchSize: 2), 4, ViolationType.ContentHashMismatch, recordsChecked: 3);
    }

    [Fact]
    public async Task Changed_payload_is_a_content_mismatch()
    {
        await Seed(4);
        await Sql($"UPDATE audit_events SET payload = jsonb_build_object('ip', '6.6.6.6') WHERE sequence = {2L}");

        AssertViolation(await Verify(), 2, ViolationType.ContentHashMismatch, recordsChecked: 1);
    }

    [Fact]
    public async Task Changed_time_is_a_record_hash_mismatch()
    {
        await Seed(4);
        await Sql($"UPDATE audit_events SET created_at = created_at + interval '1 second' WHERE sequence = {3L}");

        AssertViolation(await Verify(), 3, ViolationType.RecordHashMismatch, recordsChecked: 2);
    }

    [Fact]
    public async Task Changed_record_hash_is_a_record_hash_mismatch()
    {
        await Seed(4);
        await Sql($"UPDATE audit_events SET record_hash = repeat('a', 64) WHERE sequence = {3L}");

        AssertViolation(await Verify(), 3, ViolationType.RecordHashMismatch, recordsChecked: 2);
    }

    [Fact]
    public async Task Changed_previous_hash_is_a_broken_link()
    {
        await Seed(4);
        await Sql($"UPDATE audit_events SET previous_hash = repeat('b', 64) WHERE sequence = {3L}");

        AssertViolation(await Verify(), 3, ViolationType.PreviousHashMismatch, recordsChecked: 2);
    }

    [Fact]
    public async Task Deleted_record_in_the_middle_is_a_gap()
    {
        await Seed(5);
        await Sql($"DELETE FROM audit_events WHERE sequence = {3L}");

        // Records 1 and 2 are fine. Record 4 arrives where record 3 was expected.
        AssertViolation(await Verify(), 4, ViolationType.SequenceGap, recordsChecked: 2);
    }

    [Fact]
    public async Task Deleted_first_record_is_a_gap()
    {
        await Seed(4);
        await Sql($"DELETE FROM audit_events WHERE sequence = {1L}");

        AssertViolation(await Verify(), 2, ViolationType.SequenceGap, recordsChecked: 0);
    }

    // ---- changes that need the secret key to hide, and the attacker does not have it ----

    [Fact]
    public async Task Changed_record_rehashed_without_the_key_is_found()
    {
        await Seed(5);
        await ChangeActorAndRehashOnlyThisRecord(3, AttackerGuess);

        // The content hash fits again, but the keyed record hash cannot be computed without the key.
        AssertViolation(await Verify(), 3, ViolationType.RecordHashMismatch, recordsChecked: 2);
    }

    [Fact]
    public async Task Whole_chain_rewritten_without_the_key_is_found()
    {
        await Seed(4);
        await ChangeActorAndRehashFrom(2, AttackerGuess);

        AssertViolation(await Verify(), 2, ViolationType.RecordHashMismatch, recordsChecked: 1);
    }

    [Fact]
    public async Task Record_rehashed_with_the_key_but_not_the_next_record_breaks_the_link()
    {
        await Seed(5);
        await ChangeActorAndRehashOnlyThisRecord(3, Key);

        // Record 3 is valid on its own, but record 4 still points to the old hash of record 3.
        AssertViolation(await Verify(), 4, ViolationType.PreviousHashMismatch, recordsChecked: 3);
    }

    // ---- the chain head (the one-row bookmark) ----

    [Fact]
    public async Task Deleting_the_last_record_is_found_by_the_chain_head()
    {
        await Seed(4);
        await Sql($"DELETE FROM audit_events WHERE sequence = {4L}");

        // The chain of the three records left is fine, but the head still says that four were written.
        AssertViolation(await Verify(), 3, ViolationType.ChainHeadMismatch, recordsChecked: 3);
    }

    [Fact]
    public async Task Deleting_all_records_is_found_by_the_chain_head()
    {
        await Seed(2);
        await Sql($"DELETE FROM audit_events");

        AssertViolation(await Verify(), 0, ViolationType.ChainHeadMismatch, recordsChecked: 0);
    }

    [Fact]
    public async Task Changed_chain_head_is_found()
    {
        await Seed(3);
        await Sql($"UPDATE chain_head SET hash = repeat('a', 64)");

        AssertViolation(await Verify(), 3, ViolationType.ChainHeadMismatch, recordsChecked: 3);
    }

    [Fact]
    public async Task Deleted_chain_head_is_found()
    {
        await Seed(3);
        await Sql($"DELETE FROM chain_head");

        AssertViolation(await Verify(), 3, ViolationType.ChainHeadMismatch, recordsChecked: 3);
    }

    // ---- known limitations: these changes are NOT detected ----

    [Fact]
    public async Task Known_limitation_someone_who_knows_the_secret_key_can_rewrite_the_chain()
    {
        await Seed(4);
        await ChangeActorAndRehashFrom(2, Key);

        // The head depends only on the last sequence, which did not change.
        var result = await Verify();

        Assert.True(result.Intact);
        Assert.Equal(4, result.RecordsChecked);
    }

    [Fact]
    public async Task Known_limitation_an_old_chain_head_can_be_put_back()
    {
        await Seed(3);
        var oldHead = await ReadHead();
        await WriteOne("k4");
        await Sql($"DELETE FROM audit_events WHERE sequence = {4L}");
        await Sql($"UPDATE chain_head SET hash = {oldHead}");

        var result = await Verify();

        Assert.True(result.Intact);
        Assert.Equal(3, result.RecordsChecked);
    }

    [Fact]
    public async Task Known_limitation_the_idempotency_key_is_not_part_of_the_hash()
    {
        await Seed(3);
        await Sql($"UPDATE audit_events SET idempotency_key = 'changed' WHERE sequence = {2L}");

        Assert.True((await Verify()).Intact);
    }
}