namespace LiminalityV2.Core;

public enum ReceiveResult
{
    Accepted,         // new message, stored
    Duplicate,        // already had it
    Rejected,         // invalid
    SequenceConflict  // valid signature, unseen Id, but sequence already used
}