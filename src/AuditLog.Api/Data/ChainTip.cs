namespace AuditLog.Api.Data;

// The end of the chain as one consistent reading: the last record and the chain head.
public class ChainTip
{
    public long? LastSequence { get; set; }
    public string? HeadHash { get; set; }
}