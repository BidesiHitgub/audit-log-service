using AuditLog.Api.Helper;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AuditLog.Api.Hashing;

// Plain SHA-256, with no secret, so that the receiver of a bundle can compute the same values.
public static class ExportHasher
{
    // Each record is linked to the one before it in the bundle, starting from the genesis value.
    public static string RecordHash(string previousExportHash, long sequence, string createdAt,
                                    string contentHash, string previousHash, string recordHash) =>
        Sha256Hex(string.Join(
            CommonConstants.Separator,
            previousExportHash,
            sequence.ToString(CultureInfo.InvariantCulture),
            createdAt,
            contentHash,
            previousHash,
            recordHash));

    // Covers the scope, the time of the export, the number of records and the end of the export chain.
    public static string BundleHash(string format, string scopeType, string scopeValue, string exportedAt,
                                    int recordCount, string lastExportHash) =>
        Sha256Hex(string.Join(
            CommonConstants.Separator,
            format,
            scopeType,
            scopeValue,
            exportedAt,
            recordCount.ToString(CultureInfo.InvariantCulture),
            lastExportHash));

    private static string Sha256Hex(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}