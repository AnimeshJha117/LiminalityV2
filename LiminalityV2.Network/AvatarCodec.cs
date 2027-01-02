using LiminalityV2.Core;

namespace LiminalityV2.Network;

public static class AvatarCodec
{
    public static byte[] Encode(AvatarInfo info)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);

        writer.Write(info.OwnerId);
        writer.Write(info.Sha256);
        writer.Write(info.UpdatedAtMs);
        writer.Write(info.Signature.Length);
        writer.Write(info.Signature);
        writer.Flush();

        return stream.ToArray();
    }

    public static AvatarInfo? Decode(byte[] body)
    {
        try
        {
            using var stream = new MemoryStream(body, writable: false);
            using var reader = new BinaryReader(stream);

            var ownerId = reader.ReadString();
            var sha256 = reader.ReadString();
            var updatedAt = reader.ReadInt64();
            var sigLength = reader.ReadInt32();

            if (!Contact.IsValidUserId(ownerId) || !AvatarInfo.IsValidHash(sha256) || updatedAt < 0)
                return null;
            if (sigLength != 64 || stream.Length - stream.Position != sigLength)
                return null;

            var signature = reader.ReadBytes(sigLength);
            return new AvatarInfo(ownerId.ToLowerInvariant(), sha256.ToLowerInvariant(), updatedAt, signature);
        }
        catch (Exception)
        {
            return null;
        }
    }
}