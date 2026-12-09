using AuditLog.Api.Helper;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AuditLog.Api.Hashing;

public class EventHasher
{
    // PostgreSQL keeps microseconds, .NET keeps 7 digits (100 ns ticks).
    // Cut the last digit before hashing so the hashed value equals the stored value.
    public static DateTime TruncateToMicroseconds(DateTime utc) =>
        new(utc.Ticks - (utc.Ticks % 10), DateTimeKind.Utc);

    public static string ContentHash(string eventType, string actorId, string resourceType,
                                     string resourceId, string payloadJson) =>
        Sha256Hex(CanonicalJson.ForEvent(eventType, actorId, resourceType, resourceId, payloadJson));

    public static string RecordHash(long sequence, DateTime createdAtUtc,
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

        return Sha256Hex(input);
    }

    private static string Sha256Hex(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
