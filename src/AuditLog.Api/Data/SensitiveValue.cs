namespace AuditLog.Api.Data;

// The real value of a sensitive payload field, kept apart from the chain.
// The payload in audit_events holds only a commitment to this value.
public class SensitiveValue
{
    public long Sequence { get; set; }
    public required string FieldPath { get; set; }   // for example "account.number"
    public string? Value { get; set; }                // null after redaction
    public DateTime? RedactedAt { get; set; }         // set when the value was removed
}