using System.Buffers.Binary;
using LiminalityV2.Core;
using LiminalityV2.Crypto;

namespace LiminalityV2.Network;

internal static class MessageExchange
{
    public static async Task<SendResult> SendAsync(Stream stream, Identity me, string peerId, Message message, CancellationToken ct)
    {
        using var channel = await SecureChannel.ConnectAsync(stream, me, peerId, ct);
        await channel.SendAsync(WireKind.Prefix(WireKind.Message, MessageCodec.Encode(message)), ct);
        var reply = await channel.ReceiveAsync(ct);

        if (reply.Length == 1)
            return reply[0] == 1 ? SendResult.Delivered : SendResult.RetryLater;

        if (reply.Length == 9 && reply[0] == 2)
        {
            var peerLast = BinaryPrimitives.ReadInt64BigEndian(reply.AsSpan(1));
            if (peerLast < message.Sequence || peerLast > long.MaxValue - 10_000)
                return SendResult.RetryLater;

            return SendResult.Conflict(peerLast);
        }

        return SendResult.RetryLater;
    }
}