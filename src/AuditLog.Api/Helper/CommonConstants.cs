namespace AuditLog.Api.Helper;

public enum ApiRole { Reader, Writer }
public class CommonConstants
{

    #region HashFormat
    public const char Separator = '|';
    // Timestamp as UTC with exactly 6 fractional digits (microseconds), the precision PostgreSQL stores.
    public const string Timestamp = "yyyy-MM-dd'T'HH:mm:ss.ffffff'Z'";

    // previousHash of the first record: 64 zeros, same length as a SHA-256 hex hash.
    public const string Genesis = "0000000000000000000000000000000000000000000000000000000000000000";
    #endregion

    public const string ApiKeyHeader = "X-Api-Key";
    // Not part of the hash, safe to change.
    public const string IdempotencyKeyHeader = "Idempotency-Key";

    public const string ItemKey = "IdempotencyKey";
}
