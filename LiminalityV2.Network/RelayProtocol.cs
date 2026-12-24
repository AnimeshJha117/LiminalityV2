using System.Security.Cryptography;
using System.Text;
using LiminalityV2.Crypto;

namespace LiminalityV2.Network;

public static class RelayProtocol
{
    public const byte Register = 0x01;
    public const byte Challenge = 0x02;     
    public const byte Proof = 0x03;         
    public const byte Registered = 0x04;    
    public const byte Incoming = 0x05;      
    public const byte Connect = 0x10;       
    public const byte Connected = 0x11;     
    public const byte TargetOffline = 0x12; 
    public const byte Accept = 0x20;
    public const byte UnsupportedVersion = 0x7F;
    public const byte Version = 1;

    public const int KeySize = 32;
    public const int SessionIdSize = 16;
    public const int ChallengeSize = 32;
    public const int SignatureSize = 64;

    public static byte[] Frame(byte type, byte[]? body = null)
    {
        body ??= Array.Empty<byte>();
        var frame = new byte[1 + body.Length];
        frame[0] = type;
        body.CopyTo(frame, 1);
        return frame;
    }
    
    // The first frame on every client connection carries the protocol version.
    public static byte[] FirstFrame(byte type, byte[] body) => Frame(type, new[] { Version }.Concat(body).ToArray());

    // What a client signs to prove it owns its identity. The label stops this signature from being reused for anything else.
    public static byte[] ProofData(byte[] challenge) =>
        Encoding.UTF8.GetBytes("LiminalityV2 relay register v1").Concat(challenge).ToArray();

    // Client side
    // Registers on an open connection. Throws if the relay refuses.
    public static async Task RegisterAsync(Stream stream, Identity me, CancellationToken ct)
    {
        await Framing.WriteAsync(stream, FirstFrame(Register, me.PublicKey), ct);

        var challenge = await Framing.ReadAsync(stream, ct);
        if (challenge.Length != 1 + ChallengeSize || challenge[0] != Challenge)
            throw new InvalidDataException("Bad challenge.");

        await Framing.WriteAsync(stream, Frame(Proof, me.Sign(ProofData(challenge[1..]))), ct);

        var reply = await Framing.ReadAsync(stream, ct);
        if (reply.Length != 1 || reply[0] != Registered)
            throw new CryptographicException("Relay refused registration.");
    }

    // Waits on the control connection until someone calls. Returns the session id.
    public static async Task<byte[]> ReadIncomingAsync(Stream stream, CancellationToken ct)
    {
        var frame = await Framing.ReadAsync(stream, ct);
        if (frame.Length != 1 + SessionIdSize || frame[0] != Incoming)
            throw new InvalidDataException("Bad incoming notice.");
        return frame[1..];
    }

    // Answers a call on a NEW connection. After this the stream is piped to the caller.
    public static Task AcceptSessionAsync(Stream stream, byte[] sessionId, CancellationToken ct) =>
        Framing.WriteAsync(stream, FirstFrame(Accept, sessionId), ct);

    // Calls someone. True means they answered and the stream is now piped to them.
    public static async Task<bool> ConnectToAsync(Stream stream, byte[] targetKey, CancellationToken ct)
    {
        await Framing.WriteAsync(stream, FirstFrame(Connect, targetKey), ct);
        var reply = await Framing.ReadAsync(stream, ct);
        return reply.Length == 1 && reply[0] == Connected;
    }
}