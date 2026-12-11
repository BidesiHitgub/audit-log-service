using System.Security.Cryptography;
using System.Text;
using AuditLog.Api.Hashing;
using Xunit;

namespace AuditLog.Tests.Hashing;

public class ExportHasherTests
{
    private static string Record(string previousExportHash = "p", long sequence = 1, string createdAt = "t",
        string contentHash = "c", string previousHash = "ph", string recordHash = "rh") =>
        ExportHasher.RecordHash(previousExportHash, sequence, createdAt, contentHash, previousHash, recordHash);

    private static string Bundle(string format = "f", string scopeType = "resourceId", string scopeValue = "ACC-1",
        string exportedAt = "t", int recordCount = 2, string lastExportHash = "l") =>
        ExportHasher.BundleHash(format, scopeType, scopeValue, exportedAt, recordCount, lastExportHash);

    private static string PlainSha256(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void Record_hash_is_64_lowercase_hex() =>
        Assert.Matches("^[0-9a-f]{64}$", Record());

    [Fact]
    public void Bundle_hash_is_64_lowercase_hex() =>
        Assert.Matches("^[0-9a-f]{64}$", Bundle());

    // The receiver has no secret key. It can only compute plain SHA-256, so this is what must come out.
    [Fact]
    public void Record_hash_is_the_plain_sha256_of_the_joined_fields() =>
        Assert.Equal(PlainSha256("p|1|t|c|ph|rh"), Record());

    [Fact]
    public void Bundle_hash_is_the_plain_sha256_of_the_joined_fields() =>
        Assert.Equal(PlainSha256("f|resourceId|ACC-1|t|2|l"), Bundle());

    [Fact]
    public void Record_hash_is_stable_for_the_same_input() =>
        Assert.Equal(Record(), Record());

    [Fact]
    public void Record_hash_changes_when_any_field_changes()
    {
        var baseline = Record();

        Assert.NotEqual(baseline, Record(previousExportHash: "other"));
        Assert.NotEqual(baseline, Record(sequence: 2));
        Assert.NotEqual(baseline, Record(createdAt: "other"));
        Assert.NotEqual(baseline, Record(contentHash: "other"));
        Assert.NotEqual(baseline, Record(previousHash: "other"));
        Assert.NotEqual(baseline, Record(recordHash: "other"));
    }

    [Fact]
    public void Bundle_hash_changes_when_any_field_changes()
    {
        var baseline = Bundle();

        Assert.NotEqual(baseline, Bundle(format: "other"));
        Assert.NotEqual(baseline, Bundle(scopeType: "actorId"));
        Assert.NotEqual(baseline, Bundle(scopeValue: "ACC-2"));
        Assert.NotEqual(baseline, Bundle(exportedAt: "other"));
        Assert.NotEqual(baseline, Bundle(recordCount: 3));
        Assert.NotEqual(baseline, Bundle(lastExportHash: "other"));
    }

    [Fact]
    public void The_order_of_the_fields_matters()
    {
        // The content hash and the previous hash are swapped.
        Assert.NotEqual(
            Record(contentHash: "a", previousHash: "b"),
            Record(contentHash: "b", previousHash: "a"));
    }
}