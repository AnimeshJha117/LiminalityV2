using System.Text;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;

namespace LiminalityV2.Crypto;

public static class IdentityDerivation
{
    // FROZEN. These values are part of every identity ever created from a passphrase.
    // Changing any of them gives every existing passphrase a different ID.
    private const int Iterations = 3;
    private const int MemoryKiB = 64 * 1024;
    private const int Parallelism = 1;
    private static readonly byte[] Salt = Encoding.UTF8.GetBytes("LiminalityV2 identity v1");

    // Slow on purpose (about a second): run it once per device, at setup or restore.
    public static byte[] DeriveSeed(byte[] entropy)
    {
        var parameters = new Argon2Parameters.Builder(Argon2Parameters.Argon2id)
            .WithVersion(Argon2Parameters.Version13)
            .WithIterations(Iterations)
            .WithMemoryAsKB(MemoryKiB)
            .WithParallelism(Parallelism)
            .WithSalt(Salt)
            .Build();

        var generator = new Argon2BytesGenerator();
        generator.Init(parameters);

        var seed = new byte[32];
        generator.GenerateBytes(entropy, seed);
        return seed;
    }

    public static Identity CreateIdentity(byte[] entropy) => Identity.FromPrivateKey(DeriveSeed(entropy));
}