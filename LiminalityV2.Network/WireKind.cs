namespace LiminalityV2.Network;

// First byte of every payload sent through a SecureChannel after the handshake.
public static class WireKind
{
    public const byte Message = 0x01;   
    public const byte SyncHello = 0x02; 
    public const byte SyncState = 0x03; 
    public const byte Fetch = 0x04;     
    public const byte Batch = 0x05;     
    public const byte Done = 0x06;      

    public static byte[] Prefix(byte kind, byte[] body)
    {
        var payload = new byte[1 + body.Length];
        payload[0] = kind;
        body.CopyTo(payload, 1);
        return payload;
    }
}