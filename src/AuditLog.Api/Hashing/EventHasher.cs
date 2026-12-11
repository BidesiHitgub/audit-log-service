using AuditLog.Api.Helper;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AuditLog.Api.Hashing;

public static class EventHasher
{
    // PostgreSQL keeps microseconds, .NET keeps 7 digits (100 ns ticks).
    // Cut the last digit before hashing so the hashed value equals the stored value.
    public static DateTime TruncateToMicroseconds(DateTime utc) =>
        new(utc.Ticks - (utc.Ticks % 10), DateTimeKind.Utc);

    // Plain SHA-256, with no secret. A retry of the same event must give the same value.
    public static string ContentHash(string eventType, string actorId, string resourceType,
                                     string resourceId, string payloadJson) =>
        Sha256Hex(CanonicalJson.ForEvent(eventType, actorId, resourceType, resourceId, payloadJson));

    // HMAC-SHA256 with the secret key. Without the key nobody can compute a valid value,
    // so a record that was changed or rebuilt in the database is found by verification.
    public static string RecordHash(string chainKey, long sequence, DateTime createdAtUtc,
                                    string contentHash, string previousHash)
    {
        if (createdAtUtc.Kind != DateTimeKind.Utc)
            throw new ArgumentException("createdAt must be UTC.", nameof(createdAtUtc));

        var input = string.Join(
            CommonConstants.Separator,
            sequence.ToString(CultureInfo.InvariantCulture),
            createdAtUtc.ToString(CommonConstants.Timestamp, CultureInfo.InvariantCulture),
            contentHash,
            previousHash);

        return HmacHex(chainKey, input);
    }

    // The value kept in the one-row chain_head table. It changes with every write,
    // so a deleted last record no longer matches it.
    public static string HeadHash(string chainKey, long sequence) =>
        HmacHex(chainKey, string.Join(
            CommonConstants.Separator, "head", sequence.ToString(CultureInfo.InvariantCulture)));

    // A commitment to the real value of a sensitive field. The salt comes from the secret key, the
    // idempotency key and the field path, so a retry of the same request gives the same commitment.
    public static string Commitment(string chainKey, string idempotencyKey, string fieldPath, string value)
    {
        var salt = HmacHex(chainKey, string.Join(CommonConstants.Separator, "salt", idempotencyKey, fieldPath));
        return "sha256:" + Sha256Hex(string.Join(CommonConstants.Separator, salt, fieldPath, value));
    }

    private static string Sha256Hex(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static string HmacHex(string key, string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        return Convert.ToHexStringLower(
            HMACSHA256.HashData(Encoding.UTF8.GetBytes(key), Encoding.UTF8.GetBytes(text)));
    }
}