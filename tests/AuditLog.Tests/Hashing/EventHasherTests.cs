using AuditLog.Api.Hashing;
using AuditLog.Api.Helper;
using Xunit;

namespace AuditLog.Tests.Hashing;

public class EventHasherTests
{
    private const string Key = "test-chain-key";
    private static readonly DateTime Time = new(2026, 12, 10, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Genesis_has_hash_length() =>
        Assert.Equal(64, CommonConstants.Genesis.Length);

    [Fact]
    public void Truncate_removes_the_seventh_digit()
    {
        var withTicks = new DateTime(2026, 12, 10, 10, 0, 0, DateTimeKind.Utc).AddTicks(1234567);
        var cut = EventHasher.TruncateToMicroseconds(withTicks);
        Assert.Equal(1234560, cut.Ticks - Time.Ticks);
    }

    [Fact]
    public void Content_hash_ignores_payload_key_order() =>
        Assert.Equal(
            EventHasher.ContentHash("USER_LOGIN", "ravi", "CLIENT_ACCOUNT", "ACC-1", """{"a":1,"b":2}"""),
            EventHasher.ContentHash("USER_LOGIN", "ravi", "CLIENT_ACCOUNT", "ACC-1", """{"b":2,"a":1}"""));

    [Fact]
    public void Content_hash_changes_when_actor_changes() =>
        Assert.NotEqual(
            EventHasher.ContentHash("USER_LOGIN", "ravi", "CLIENT_ACCOUNT", "ACC-1", "{}"),
            EventHasher.ContentHash("USER_LOGIN", "hacker", "CLIENT_ACCOUNT", "ACC-1", "{}"));

    [Fact]
    public void Content_hash_is_64_lowercase_hex() =>
        Assert.Matches("^[0-9a-f]{64}$",
            EventHasher.ContentHash("USER_LOGIN", "ravi", "CLIENT_ACCOUNT", "ACC-1", "{}"));

    [Fact]
    public void Record_hash_is_64_lowercase_hex() =>
        Assert.Matches("^[0-9a-f]{64}$",
            EventHasher.RecordHash(Key, 1, Time, "c", CommonConstants.Genesis));

    [Fact]
    public void Record_hash_is_stable_for_same_input() =>
        Assert.Equal(
            EventHasher.RecordHash(Key, 1, Time, "c", CommonConstants.Genesis),
            EventHasher.RecordHash(Key, 1, Time, "c", CommonConstants.Genesis));

    [Theory]
    [InlineData(2, "c", "p")]          // different sequence
    [InlineData(1, "other", "p")]      // different contentHash
    [InlineData(1, "c", "other")]      // different previousHash
    public void Record_hash_changes_when_any_input_changes(long sequence, string content, string previous)
    {
        var baseline = EventHasher.RecordHash(Key, 1, Time, "c", "p");
        Assert.NotEqual(baseline, EventHasher.RecordHash(Key, sequence, Time, content, previous));
    }

    [Fact]
    public void Record_hash_changes_when_time_changes() =>
        Assert.NotEqual(
            EventHasher.RecordHash(Key, 1, Time, "c", "p"),
            EventHasher.RecordHash(Key, 1, Time.AddTicks(10), "c", "p"));

    [Fact]
    public void Record_hash_changes_when_the_key_changes() =>
        Assert.NotEqual(
            EventHasher.RecordHash("key-one", 1, Time, "c", "p"),
            EventHasher.RecordHash("key-two", 1, Time, "c", "p"));

    [Fact]
    public void Record_hash_rejects_non_utc_time() =>
        Assert.Throws<ArgumentException>(() =>
            EventHasher.RecordHash(Key, 1, new DateTime(2026, 12, 10, 10, 0, 0, DateTimeKind.Unspecified), "c", "p"));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void Record_hash_rejects_an_empty_key(string? key) =>
        Assert.ThrowsAny<ArgumentException>(() => EventHasher.RecordHash(key!, 1, Time, "c", "p"));

    [Fact]
    public void Head_hash_is_stable_and_follows_the_sequence_and_the_key()
    {
        Assert.Equal(EventHasher.HeadHash(Key, 5), EventHasher.HeadHash(Key, 5));
        Assert.NotEqual(EventHasher.HeadHash(Key, 5), EventHasher.HeadHash(Key, 4));
        Assert.NotEqual(EventHasher.HeadHash("key-one", 5), EventHasher.HeadHash("key-two", 5));
    }

    // ---- commitment to a sensitive value ----

    [Fact]
    public void Commitment_has_the_prefix_and_64_lowercase_hex() =>
        Assert.Matches("^sha256:[0-9a-f]{64}$",
            EventHasher.Commitment(Key, "k1", "account.number", "1234567890"));

    [Fact]
    public void Commitment_is_stable_for_the_same_input() =>
        Assert.Equal(
            EventHasher.Commitment(Key, "k1", "account.number", "1234567890"),
            EventHasher.Commitment(Key, "k1", "account.number", "1234567890"));

    [Fact]
    public void Commitment_changes_when_the_value_changes() =>
        Assert.NotEqual(
            EventHasher.Commitment(Key, "k1", "account.number", "1234567890"),
            EventHasher.Commitment(Key, "k1", "account.number", "1234567891"));

    [Fact]
    public void Commitment_changes_when_the_field_path_changes() =>
        Assert.NotEqual(
            EventHasher.Commitment(Key, "k1", "account.number", "1234567890"),
            EventHasher.Commitment(Key, "k1", "account.id", "1234567890"));

    [Fact]
    public void Commitment_changes_when_the_idempotency_key_changes() =>
        Assert.NotEqual(
            EventHasher.Commitment(Key, "k1", "account.number", "1234567890"),
            EventHasher.Commitment(Key, "k2", "account.number", "1234567890"));

    [Fact]
    public void Commitment_changes_when_the_secret_key_changes() =>
        Assert.NotEqual(
            EventHasher.Commitment("key-one", "k1", "account.number", "1234567890"),
            EventHasher.Commitment("key-two", "k1", "account.number", "1234567890"));

    [Fact]
    public void Commitment_does_not_contain_the_real_value() =>
        Assert.DoesNotContain("1234567890",
            EventHasher.Commitment(Key, "k1", "account.number", "1234567890"));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void Commitment_rejects_an_empty_secret_key(string? key) =>
        Assert.ThrowsAny<ArgumentException>(() =>
            EventHasher.Commitment(key!, "k1", "account.number", "1234567890"));
}