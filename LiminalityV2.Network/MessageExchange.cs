using LiminalityV2.Core;
using LiminalityV2.Crypto;

namespace LiminalityV2.Network;

internal static class MessageExchange
{
    public static async Task<bool> SendAsync(Stream stream, Identity me, string peerId, Message message, CancellationToken ct)
    {
        using var channel = await SecureChannel.ConnectAsync(stream, me, peerId, ct);
        await channel.SendAsync(WireKind.Prefix(WireKind.Message, MessageCodec.Encode(message)), ct);
        var reply = await channel.ReceiveAsync(ct);
        return reply.Length == 1 && reply[0] == 1;
    }
}