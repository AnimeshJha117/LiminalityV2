namespace LiminalityV2.Core;

public enum ReceiveResult
{
    Accepted,   // new message, stored
    Duplicate,  // already had it
    Rejected    // invalid or conflicting
}