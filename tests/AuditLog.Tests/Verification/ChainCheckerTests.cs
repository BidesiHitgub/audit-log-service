using AuditLog.Api.Data;
using AuditLog.Api.Hashing;
using AuditLog.Api.Helper;
using AuditLog.Api.Verification;
using Xunit;

namespace AuditLog.Tests.Verification;

public class ChainCheckerTests
{
    private const string Key = "test-chain-key";
    private const string Payload = """{"ip":"10.0.0.1"}""";
    private static readonly string Genesis = CommonConstants.Genesis;

    // Builds a record with correct hashes.
    private static AuditEvent Make(long sequence, string previousHash)
    {
        var createdAt = new DateTime(2026, 12, 10, 10, 0, 0, DateTimeKind.Utc).AddMinutes(sequence);
        var contentHash = EventHasher.ContentHash("USER_LOGIN", "ravi", "CLIENT_ACCOUNT", "ACC-1", Payload);
        return new AuditEvent
        {
            Sequence = sequence,
            IdempotencyKey = $"k{sequence}",
            EventType = "USER_LOGIN",
            ActorId = "ravi",
            ResourceType = "CLIENT_ACCOUNT",
            ResourceId = "ACC-1",
            Payload = Payload,
            CreatedAt = createdAt,
            ContentHash = contentHash,
            PreviousHash = previousHash,
            RecordHash = EventHasher.RecordHash(Key, sequence, createdAt, contentHash, previousHash)
        };
    }

    [Fact]
    public void Valid_first_record_passes() =>
        Assert.Null(ChainChecker.Check(Key, Make(1, Genesis), 1, Genesis));

    [Fact]
    public void Valid_later_record_passes()
    {
        var first = Make(1, Genesis);
        var second = Make(2, first.RecordHash);
        Assert.Null(ChainChecker.Check(Key, second, 2, first.RecordHash));
    }

    [Fact]
    public void Wrong_sequence_is_a_gap() =>
        Assert.Equal(ViolationType.SequenceGap, ChainChecker.Check(Key, Make(4, Genesis), 3, Genesis));

    [Fact]
    public void Wrong_previous_hash_is_a_broken_link() =>
        Assert.Equal(ViolationType.PreviousHashMismatch,
            ChainChecker.Check(Key, Make(1, Genesis), 1, new string('b', 64)));

    [Fact]
    public void Changed_actor_is_a_content_mismatch()
    {
        var record = Make(1, Genesis);
        record.ActorId = "hacker";
        Assert.Equal(ViolationType.ContentHashMismatch, ChainChecker.Check(Key, record, 1, Genesis));
    }

    [Fact]
    public void Changed_payload_is_a_content_mismatch()
    {
        var record = Make(1, Genesis);
        record.Payload = """{"ip":"6.6.6.6"}""";
        Assert.Equal(ViolationType.ContentHashMismatch, ChainChecker.Check(Key, record, 1, Genesis));
    }

    [Fact]
    public void Changed_time_is_a_record_hash_mismatch()
    {
        var record = Make(1, Genesis);
        record.CreatedAt = record.CreatedAt.AddSeconds(1);
        Assert.Equal(ViolationType.RecordHashMismatch, ChainChecker.Check(Key, record, 1, Genesis));
    }

    [Fact]
    public void Changed_record_hash_is_a_record_hash_mismatch()
    {
        var record = Make(1, Genesis);
        record.RecordHash = new string('a', 64);
        Assert.Equal(ViolationType.RecordHashMismatch, ChainChecker.Check(Key, record, 1, Genesis));
    }

    [Fact]
    public void Record_hash_made_without_the_secret_key_is_a_record_hash_mismatch() =>
        Assert.Equal(ViolationType.RecordHashMismatch,
            ChainChecker.Check("another-key", Make(1, Genesis), 1, Genesis));

    [Fact]
    public void A_gap_is_reported_before_other_problems()
    {
        var record = Make(4, Genesis);
        record.ActorId = "hacker";
        Assert.Equal(ViolationType.SequenceGap, ChainChecker.Check(Key, record, 3, Genesis));
    }
}