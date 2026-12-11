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

namespace AuditLog.Tests.Service;

public class AuditRedactionTests : IClassFixture<PostgresFixture>
{
    private static readonly IConfiguration Config = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Limits:MaxPayloadBytes"] = "65536",
            ["Limits:VerifyBatchSize"] = "2",
            ["Security:ChainKey"] = "test-chain-key"
        })
        .Build();

    private const string AccountPayload = """{"account":{"number":"1234567890"},"ip":"10.0.0.1"}""";

    private readonly PostgresFixture _pg;

    public AuditRedactionTests(PostgresFixture pg)
    {
        _pg = pg;
        _pg.ResetAsync().GetAwaiter().GetResult();   // every test starts with empty tables
    }

    private async Task<WriteResult> WriteSensitive(string key, params string[] paths)
    {
        await using var db = _pg.NewDb();
        IAuditWriteService service = new AuditWriteService(new AuditRepository(db), Config);
        return await service.WriteAsync(key, new CreateAuditEventRequest
        {
            EventType = "ACCOUNT_VIEWED",
            ActorId = "ravi",
            ResourceType = "CLIENT_ACCOUNT",
            ResourceId = "ACC-123",
            Payload = JsonSerializer.Deserialize<JsonElement>(AccountPayload),
            SensitiveFields = paths.ToList()
        });
    }

    private async Task<RedactionResult> Redact(long sequence, string fieldPath)
    {
        await using var db = _pg.NewDb();
        IAuditRedactionService service = new AuditRedactionService(
            new AuditRepository(db), TimeProvider.System);
        return await service.RedactAsync(new RedactRequest { Sequence = sequence, FieldPath = fieldPath });
    }

    private async Task<VerifyResult> Verify()
    {
        await using var db = _pg.NewDb();
        IAuditReadService service = new AuditReadService(new AuditReadRepository(db), Config);
        return await service.VerifyAsync();
    }

    private async Task<(string Payload, string ContentHash, string RecordHash)> ReadRecord(long sequence)
    {
        await using var db = _pg.NewDb();
        var e = await db.AuditEvents.AsNoTracking().SingleAsync(x => x.Sequence == sequence);
        return (e.Payload, e.ContentHash, e.RecordHash);
    }

    private async Task<SensitiveValueRow> ReadValue(long sequence, string path)
    {
        await using var db = _pg.NewDb();
        var v = await db.SensitiveValues.AsNoTracking()
            .SingleAsync(x => x.Sequence == sequence && x.FieldPath == path);
        return new SensitiveValueRow(v.Value, v.RedactedAt);
    }

    private record SensitiveValueRow(string? Value, DateTime? RedactedAt);

    [Fact]
    public async Task Redaction_removes_the_real_value_and_marks_the_time()
    {
        var sequence = (await WriteSensitive("s1", "account.number")).Event!.Sequence;

        var result = await Redact(sequence, "account.number");

        Assert.Equal(RedactionOutcome.Redacted, result.Outcome);
        var row = await ReadValue(sequence, "account.number");
        Assert.Null(row.Value);
        Assert.NotNull(row.RedactedAt);
    }

    [Fact]
    public async Task Redaction_leaves_the_record_and_its_hashes_exactly_as_they_were()
    {
        var sequence = (await WriteSensitive("s1", "account.number")).Event!.Sequence;
        var before = await ReadRecord(sequence);

        await Redact(sequence, "account.number");

        Assert.Equal(before, await ReadRecord(sequence));
    }

    [Fact]
    public async Task Verification_is_intact_after_redaction()
    {
        await WriteSensitive("s1", "account.number");
        await WriteSensitive("s2", "account.number");
        await WriteSensitive("s3", "account.number");

        await Redact(2, "account.number");

        var result = await Verify();
        Assert.True(result.Intact);
        Assert.Equal(3, result.RecordsChecked);
    }

    [Fact]
    public async Task Verification_is_intact_when_every_record_is_redacted()
    {
        for (var i = 1; i <= 3; i++)
        {
            await WriteSensitive($"s{i}", "account.number");
            await Redact(i, "account.number");
        }

        Assert.True((await Verify()).Intact);
    }

    [Fact]
    public async Task Redacting_one_record_does_not_touch_another()
    {
        await WriteSensitive("s1", "account.number");
        await WriteSensitive("s2", "account.number");

        await Redact(1, "account.number");

        var other = await ReadValue(2, "account.number");
        Assert.Equal("1234567890", other.Value);
        Assert.Null(other.RedactedAt);
    }

    [Fact]
    public async Task A_second_redaction_says_it_was_already_done_and_keeps_the_first_time()
    {
        await WriteSensitive("s1", "account.number");
        await Redact(1, "account.number");
        var firstTime = (await ReadValue(1, "account.number")).RedactedAt;

        var again = await Redact(1, "account.number");

        Assert.Equal(RedactionOutcome.AlreadyRedacted, again.Outcome);
        Assert.Equal(firstTime, (await ReadValue(1, "account.number")).RedactedAt);
    }

    [Fact]
    public async Task A_field_that_was_never_stored_is_not_found()
    {
        await WriteSensitive("s1", "account.number");

        Assert.Equal(RedactionOutcome.NotFound, (await Redact(1, "nope")).Outcome);
    }

    [Fact]
    public async Task A_sequence_that_does_not_exist_is_not_found() =>
        Assert.Equal(RedactionOutcome.NotFound, (await Redact(999, "account.number")).Outcome);

    [Theory]
    [InlineData(null, "account.number")]
    [InlineData(0L, "account.number")]
    [InlineData(-1L, "account.number")]
    [InlineData(1L, null)]
    [InlineData(1L, "   ")]
    public async Task A_request_without_a_sequence_or_a_field_is_invalid(long? sequence, string? fieldPath)
    {
        await using var db = _pg.NewDb();
        IAuditRedactionService service = new AuditRedactionService(new AuditRepository(db), TimeProvider.System);

        var result = await service.RedactAsync(new RedactRequest { Sequence = sequence, FieldPath = fieldPath });

        Assert.Equal(RedactionOutcome.Invalid, result.Outcome);
        Assert.NotEmpty(result.Errors!);
    }

    [Fact]
    public async Task A_retry_after_redaction_does_not_bring_the_value_back()
    {
        await WriteSensitive("s1", "account.number");
        await Redact(1, "account.number");

        var again = await WriteSensitive("s1", "account.number");

        Assert.Equal(WriteOutcome.Duplicate, again.Outcome);
        Assert.Null((await ReadValue(1, "account.number")).Value);
    }

    [Fact]
    public async Task A_record_written_after_a_redaction_links_to_the_redacted_one_and_the_chain_stays_intact()
    {
        await WriteSensitive("s1", "account.number");
        await Redact(1, "account.number");

        await WriteSensitive("s2", "account.number");

        var result = await Verify();
        Assert.True(result.Intact);
        Assert.Equal(2, result.RecordsChecked);
    }

    [Fact]
    public async Task Redaction_does_not_change_the_chain_head()
    {
        await WriteSensitive("s1", "account.number");
        await using var before = _pg.NewDb();
        var headBefore = (await before.ChainHeads.AsNoTracking().SingleAsync()).Hash;

        await Redact(1, "account.number");

        await using var after = _pg.NewDb();
        Assert.Equal(headBefore, (await after.ChainHeads.AsNoTracking().SingleAsync()).Hash);
    }

    // ---- known limitation ----

    [Fact]
    public async Task Known_limitation_a_stored_commitment_cannot_be_checked_against_the_real_value_after_redaction()
    {
        await WriteSensitive("s1", "account.number");
        await Redact(1, "account.number");

        // The real value is gone and the salt needs the secret key, so nobody can recompute the commitment.
        // The record is still valid on its own, because its hash was made from the commitment.
        Assert.True((await Verify()).Intact);
        Assert.Null((await ReadValue(1, "account.number")).Value);
    }
}