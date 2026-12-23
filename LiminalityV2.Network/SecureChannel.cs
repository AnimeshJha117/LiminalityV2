using System.Security.Cryptography;
using System.Text;
using LiminalityV2.Crypto;

namespace LiminalityV2.Network;

public sealed class SecureChannel : IDisposable
{
    private const byte Version = 1;
    private const int KeySize = 32;
    private const int SignatureSize = 64;

    private static readonly byte[] Label = Encoding.UTF8.GetBytes("LiminalityV2 handshake v1");

    private readonly Stream _stream;
    private readonly SecureSession _session;
    
    public string PeerId { get; }

    private SecureChannel(Stream stream, SecureSession session, string peerId)
    {
        _stream = stream;
        _session = session;
        PeerId = peerId;
    }
    
    public static async Task<SecureChannel> ConnectAsync(
        Stream stream, Identity me, string expectedPeerId, CancellationToken ct)
    {
        byte[] expectedKey;
        try { expectedKey = Convert.FromHexString(expectedPeerId); }
        catch (FormatException) { throw new ArgumentException("Invalid peer id."); }
        if (expectedKey.Length != KeySize) throw new ArgumentException("Invalid peer id.");

        var ephemeral = new EphemeralKey();

        var hello1 = new byte[1 + KeySize * 3];
        hello1[0] = Version;
        me.PublicKey.CopyTo(hello1, 1);
        ephemeral.PublicKey.CopyTo(hello1, 1 + KeySize);
        expectedKey.CopyTo(hello1, 1 + KeySize * 2);
        await Framing.WriteAsync(stream, hello1, ct);

        var hello2 = await Framing.ReadAsync(stream, ct);
        if (hello2.Length != KeySize * 2 + SignatureSize)
            throw new InvalidDataException("Bad handshake reply.");

        var responderId = hello2[..KeySize];
        var responderEphemeral = hello2[KeySize..(KeySize * 2)];
        var responderSignature = hello2[(KeySize * 2)..];

        if (!CryptographicOperations.FixedTimeEquals(responderId, expectedKey))
            throw new CryptographicException("Peer identity mismatch.");

        var transcript = Transcript(me.PublicKey, ephemeral.PublicKey, responderId, responderEphemeral);
        if (!Identity.Verify(responderId, SignedData("responder", transcript), responderSignature))
            throw new CryptographicException("Peer signature invalid.");

        var secret = ephemeral.DeriveSharedSecret(responderEphemeral);
        await Framing.WriteAsync(stream, me.Sign(SignedData("initiator", transcript)), ct);

        var session = SecureSession.Create(secret, transcript, isInitiator: true);
        return new SecureChannel(stream, session, expectedPeerId);
    }
    
    public static async Task<SecureChannel> AcceptAsync(
        Stream stream, Identity me, CancellationToken ct)
    {
        var hello1 = await Framing.ReadAsync(stream, ct);
        if (hello1.Length != 1 + KeySize * 3 || hello1[0] != Version)
            throw new InvalidDataException("Bad handshake.");

        var initiatorId = hello1[1..(1 + KeySize)];
        var initiatorEphemeral = hello1[(1 + KeySize)..(1 + KeySize * 2)];
        var target = hello1[(1 + KeySize * 2)..];

        if (!CryptographicOperations.FixedTimeEquals(target, me.PublicKey))
            throw new CryptographicException("Not addressed to me.");

        var ephemeral = new EphemeralKey();
        var transcript = Transcript(initiatorId, initiatorEphemeral, me.PublicKey, ephemeral.PublicKey);

        var hello2 = new byte[KeySize * 2 + SignatureSize];
        me.PublicKey.CopyTo(hello2, 0);
        ephemeral.PublicKey.CopyTo(hello2, KeySize);
        me.Sign(SignedData("responder", transcript)).CopyTo(hello2, KeySize * 2);
        await Framing.WriteAsync(stream, hello2, ct);

        var initiatorSignature = await Framing.ReadAsync(stream, ct);
        if (initiatorSignature.Length != SignatureSize || !Identity.Verify(initiatorId, SignedData("initiator", transcript), initiatorSignature))
            throw new CryptographicException("Peer signature invalid.");

        var secret = ephemeral.DeriveSharedSecret(initiatorEphemeral);
        var session = SecureSession.Create(secret, transcript, isInitiator: false);
        return new SecureChannel(stream, session, Convert.ToHexString(initiatorId).ToLowerInvariant());
    }

    public Task SendAsync(byte[] data, CancellationToken ct) => Framing.WriteAsync(_stream, _session.Encrypt(data), ct);

    public async Task<byte[]> ReceiveAsync(CancellationToken ct) => _session.Decrypt(await Framing.ReadAsync(_stream, ct));

    private static byte[] Transcript(byte[] initiatorId, byte[] initiatorEphemeral,
        byte[] responderId, byte[] responderEphemeral) => SHA256.HashData(Label
            .Concat(initiatorId).Concat(initiatorEphemeral)
            .Concat(responderId).Concat(responderEphemeral)
            .ToArray());

    private static byte[] SignedData(string role, byte[] transcript) => Encoding.UTF8.GetBytes($"LiminalityV2 {role} signature v1").Concat(transcript).ToArray();

    public void Dispose() => _session.Dispose();
}