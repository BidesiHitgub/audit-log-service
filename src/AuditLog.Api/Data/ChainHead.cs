namespace AuditLog.Api.Data;

// The bookmark: a table with exactly one row.
// Hash = HMAC(secret key, latest sequence). It is renewed on every write.
public class ChainHead
{
    public int Id { get; set; } = 1;
    public required string Hash { get; set; }
}