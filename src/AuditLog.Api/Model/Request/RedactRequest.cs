namespace AuditLog.Api.Model.Request;

public class RedactRequest
{
    public long? Sequence { get; set; }
    public string? FieldPath { get; set; }
}