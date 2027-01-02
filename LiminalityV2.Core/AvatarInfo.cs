using System.Text;

namespace LiminalityV2.Core;

public sealed record AvatarInfo(string OwnerId, string Sha256, long UpdatedAtMs, byte[] Signature)
{
    public const int MaxBytes = 256 * 1024;
    public const int MaxEdge = 256;
    private const string DomainTag = "liminality-avatar:1";

    public bool IsCleared => Sha256.Length == 0;

    public static bool IsValidHash(string? hash) => hash is not null &&
                                                    (hash.Length == 0 || (hash.Length == 64 && hash.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'))));

    public byte[] GetSignableBytes()
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8);

        writer.Write(DomainTag);
        writer.Write(OwnerId);
        writer.Write(Sha256);
        writer.Write(UpdatedAtMs);
        writer.Flush();

        return stream.ToArray();
    }
}