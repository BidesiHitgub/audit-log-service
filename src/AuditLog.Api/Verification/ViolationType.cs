namespace AuditLog.Api.Verification;

public static class ViolationType
{
    public const string SequenceGap = "SEQUENCE_GAP";
    public const string PreviousHashMismatch = "PREVIOUS_HASH_MISMATCH";
    public const string ContentHashMismatch = "CONTENT_HASH_MISMATCH";
    public const string RecordHashMismatch = "RECORD_HASH_MISMATCH";

    public const string ChainHeadMismatch = "CHAIN_HEAD_MISMATCH";
}