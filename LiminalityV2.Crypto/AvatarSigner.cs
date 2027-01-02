using LiminalityV2.Core;

namespace LiminalityV2.Crypto;

public static class AvatarSigner
{
    public static AvatarInfo Create(Identity owner, string sha256, long updatedAtMs)
    {
        var normalizedHash = sha256.ToLowerInvariant();
        if (!AvatarInfo.IsValidHash(normalizedHash))
            throw new ArgumentException("Invalid avatar hash.", nameof(sha256));

        var unsigned = new AvatarInfo(owner.UserId, normalizedHash, updatedAtMs, Array.Empty<byte>());
        return unsigned with { Signature = owner.Sign(unsigned.GetSignableBytes()) };
    }

    public static bool Verify(AvatarInfo info)
    {
        if (!Contact.IsValidUserId(info.OwnerId)) return false;
        if (!AvatarInfo.IsValidHash(info.Sha256)) return false;
        if (info.UpdatedAtMs < 0) return false;

        byte[] publicKey;
        try { publicKey = Convert.FromHexString(info.OwnerId); }
        catch (FormatException) { return false; }

        if (publicKey.Length != 32) return false;

        return Identity.Verify(publicKey, info.GetSignableBytes(), info.Signature);
    }
}