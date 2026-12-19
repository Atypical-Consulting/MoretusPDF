using System.Security.Cryptography;

namespace MoretusPDF.Pdf.Security;

/// <summary>
/// The AES encryption the security handler needs: the platform <see cref="Aes"/> where it exists,
/// <see cref="ManagedAes"/> where it throws <see cref="PlatformNotSupportedException"/> (browser-wasm).
/// The platform is probed once per process; both paths give the same bytes, so output does not
/// depend on where it was made.
/// </summary>
internal static class AesCipher
{
    private static readonly Lazy<bool> PlatformAvailable = new(() => Probe(Aes.Create));

    private static readonly AsyncLocal<bool> ManagedForced = new();

    /// <summary>True when calls on this flow go through <see cref="ManagedAes"/>.</summary>
    public static bool UsesManaged => ManagedForced.Value || !PlatformAvailable.Value;

    /// <summary>
    /// CBC encryption of <paramref name="data"/> under <paramref name="key"/> (16, 24 or 32 bytes) and the
    /// 16-byte <paramref name="iv"/>, with PKCS#7 padding when <paramref name="pad"/> is set (otherwise the
    /// length must be a multiple of 16). The IV is not part of the result.
    /// </summary>
    public static byte[] EncryptCbc(ReadOnlySpan<byte> key, ReadOnlySpan<byte> iv, ReadOnlySpan<byte> data, bool pad)
    {
        if (UsesManaged)
        {
            return new ManagedAes(key).EncryptCbc(iv, data, pad);
        }

        using Aes aes = Platform(key);
        return aes.EncryptCbc(data, iv, pad ? PaddingMode.PKCS7 : PaddingMode.None);
    }

    /// <summary>ECB encryption of exactly one 16-byte <paramref name="block"/>, without padding.</summary>
    public static byte[] EncryptEcbBlock(ReadOnlySpan<byte> key, ReadOnlySpan<byte> block)
    {
        if (UsesManaged)
        {
            return new ManagedAes(key).EncryptEcbBlock(block);
        }

        using Aes aes = Platform(key);
        return aes.EncryptEcb(block, PaddingMode.None);
    }

    /// <summary>
    /// Routes every call on the current async flow through <see cref="ManagedAes"/> until the result is
    /// disposed. Flow-local, so tests running in parallel do not see each other's choice.
    /// </summary>
    public static IDisposable ForceManaged()
    {
        bool previous = ManagedForced.Value;
        ManagedForced.Value = true;
        return new Restore(previous);
    }

    /// <summary>
    /// False when <paramref name="create"/>, or the first encryption with what it returns, throws
    /// <see cref="PlatformNotSupportedException"/>: browser-wasm creates the object and only throws when it is used.
    /// </summary>
    internal static bool Probe(Func<Aes> create)
    {
        try
        {
            using Aes aes = create();
            aes.Key = new byte[32];
            _ = aes.EncryptEcb(new byte[16], PaddingMode.None);
            return true;
        }
        catch (PlatformNotSupportedException)
        {
            return false;
        }
    }

    private static Aes Platform(ReadOnlySpan<byte> key)
    {
        Aes aes = Aes.Create();
        aes.Key = key.ToArray();
        return aes;
    }

    private sealed class Restore(bool previous) : IDisposable
    {
        public void Dispose() => ManagedForced.Value = previous;
    }
}
