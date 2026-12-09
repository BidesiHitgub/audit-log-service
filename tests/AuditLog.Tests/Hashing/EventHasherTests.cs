using AuditLog.Api.Hashing;
using AuditLog.Api.Helper;
using System;
using System.Collections.Generic;
using System.Text;

namespace AuditLog.Tests.Hashing;

public class EventHasherTests
{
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
    public void Content_hash_is_64_lowercase_hex()
    {
        var h = EventHasher.ContentHash("USER_LOGIN", "ravi", "CLIENT_ACCOUNT", "ACC-1", "{}");
        Assert.Matches("^[0-9a-f]{64}$", h);
    }

    [Fact]
    public void Record_hash_is_stable_for_same_input() =>
        Assert.Equal(
            EventHasher.RecordHash(1, Time, "c", CommonConstants.Genesis),
            EventHasher.RecordHash(1, Time, "c", CommonConstants.Genesis));

    [Theory]
    [InlineData(2, "c", "p")]          // different sequence
    [InlineData(1, "other", "p")]      // different contentHash
    [InlineData(1, "c", "other")]      // different previousHash
    public void Record_hash_changes_when_any_input_changes(long sequence, string content, string previous)
    {
        var baseline = EventHasher.RecordHash(1, Time, "c", "p");
        Assert.NotEqual(baseline, EventHasher.RecordHash(sequence, Time, content, previous));
    }

    [Fact]
    public void Record_hash_changes_when_time_changes() =>
        Assert.NotEqual(
            EventHasher.RecordHash(1, Time, "c", "p"),
            EventHasher.RecordHash(1, Time.AddTicks(10), "c", "p"));

    [Fact]
    public void Record_hash_rejects_non_utc_time() =>
        Assert.Throws<ArgumentException>(() =>
            EventHasher.RecordHash(1, new DateTime(2026, 12, 10, 10, 0, 0, DateTimeKind.Unspecified), "c", "p"));
}
