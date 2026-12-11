namespace AuditLog.Api.Helper;

public class CommonConstants
{

    #region HashFormat
    public const char Separator = '|';
    // Timestamp as UTC with exactly 6 fractional digits (microseconds), the precision PostgreSQL stores.
    public const string Timestamp = "yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'";

    // previousHash of the first record: 64 zeros, same length as a SHA-256 hex hash.
    public const string Genesis = "0000000000000000000000000000000000000000000000000000000000000000";
    #endregion

    // Not part of the hash. Safe to change.
    public const string ApiKeyHeader = "X-Api-Key";
    public const string IdempotencyKeyHeader = "Idempotency-Key";
    public const string IdempotencyKeyItem = "IdempotencyKey";

    // Key of the database lock that serializes writes to the chain.
    // Every instance of the service must use the same number.
    public const long ChainLockKey = 727001;

    // Not part of the hash. Name of the setting that holds the secret key.
    public const string ChainKeySetting = "Security:ChainKey";

    // Part of the export hash. Never change it, or every bundle that was made before would fail its check.
    public const string ExportFormat = "audit-export-v1";

    // Not part of any hash. The resource type that marks the data of a client account.
    public const string ClientAccountResourceType = "CLIENT_ACCOUNT";
}
