using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace MoretusPDF.Pdf.Security;

/// <summary>
/// The "random" values of the AES-256 (R6) security handler: the 32-byte file key, the U and O salts
/// (8-byte validation salt then 8-byte key salt each), the 4 random bytes of /Perms, and one 16-byte
/// IV per encrypted string or stream.
/// <para>
/// <b>Derived</b> (<see cref="Derived"/>, the default): every value is HMAC-SHA256 keyed by a seed
/// (<see cref="Seed"/>, from the content and permissions only), so the same document, passwords and
/// permissions give the same bytes. The salts and /Perms bytes are <c>HMAC-SHA256(seed, label)</c>
/// truncated, with the labels <c>"u-salts"</c> (16 bytes), <c>"o-salts"</c> (16) and <c>"perms"</c> (4).
/// The file key mixes in the Algorithm 2.B key hashes of both passwords (<see cref="DeriveFileKey"/>), so
/// a password reaches nothing written in clear without the slow hash.
/// The IV of the <c>ordinal</c>-th string or stream of object <c>objectNumber</c> is
/// <c>HMAC-SHA256(fileKey, "iv" ‖ objectNumber ‖ ordinal)[..16]</c>, both numbers as 32-bit
/// little-endian, so it does not depend on the order objects are encrypted in.
/// </para>
/// <para>
/// <b>Drawn</b> (<see cref="Drawn"/>, a caller's <see cref="RandomNumberGenerator"/>): the values are
/// read from the source in this fixed order: the file key (32 bytes), the U salts (16), the O salts
/// (16), the /Perms bytes (4), then 16 bytes per IV in the order the strings and streams are written.
/// A deterministic source therefore gives fixed output.
/// </para>
/// </summary>
internal sealed class EncryptionRandomness
{
    private const string SeedDomain = "MoretusPDF/StandardSecurityHandler/R6/v2";

    private readonly RandomNumberGenerator? source;

    private readonly byte[]? seed;

    private byte[]? fileKey;

    private EncryptionRandomness(byte[]? fileKey, byte[] userSalts, byte[] ownerSalts, byte[] permsBytes, byte[]? seed, RandomNumberGenerator? source)
    {
        this.fileKey = fileKey;
        UserSalts = userSalts;
        OwnerSalts = ownerSalts;
        PermsBytes = permsBytes;
        this.seed = seed;
        this.source = source;
    }

    /// <summary>The 32-byte file encryption key. A derived key exists once <see cref="DeriveFileKey"/> has run.</summary>
    public byte[] FileKey => fileKey ?? throw new InvalidOperationException("The derived file key needs the password key hashes: call DeriveFileKey first.");

    /// <summary>The user validation salt (bytes 0 to 7) then the user key salt (8 to 15).</summary>
    public byte[] UserSalts { get; }

    /// <summary>The owner validation salt (bytes 0 to 7) then the owner key salt (8 to 15).</summary>
    public byte[] OwnerSalts { get; }

    /// <summary>The 4 random bytes that end the /Perms plaintext.</summary>
    public byte[] PermsBytes { get; }

    /// <summary>
    /// The seed of the derived values: SHA-256 of a domain tag, /P (32-bit little-endian),
    /// <paramref name="encryptMetadata"/> (one byte) and <paramref name="contentHash"/>, the SHA-256 of
    /// the unencrypted object bodies in object order. The passwords are not part of it: the salts it
    /// gives are written in clear, so a seed holding the passwords would let a guess be checked with one
    /// SHA-256 instead of the slow Algorithm 2.B hash.
    /// </summary>
    public static byte[] Seed(int permissions, bool encryptMetadata, ReadOnlySpan<byte> contentHash)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.ASCII.GetBytes(SeedDomain));
        AppendInt(hash, permissions);
        hash.AppendData([encryptMetadata ? (byte)1 : (byte)0]);
        hash.AppendData(contentHash);
        return hash.GetHashAndReset();
    }

    /// <summary>Values derived from <paramref name="seed"/> by HMAC-SHA256 (see the type remarks).</summary>
    public static EncryptionRandomness Derived(ReadOnlySpan<byte> seed) =>
        new(fileKey: null, Label(seed, "u-salts", 16), Label(seed, "o-salts", 16), Label(seed, "perms", 4), seed.ToArray(), source: null);

    /// <summary>
    /// Derives the file key as <c>HMAC-SHA256(seed, "file-key" ‖ userKeyHash ‖ ownerKeyHash)</c>, where
    /// the two hashes are the Algorithm 2.B hashes of the user and owner passwords with their key salts
    /// (the keys that wrap the file key in /UE and /OE). The passwords thus reach the file key only through
    /// the slow hash. Drawn values keep the key read from the source, and this does nothing.
    /// </summary>
    public void DeriveFileKey(ReadOnlySpan<byte> userKeyHash, ReadOnlySpan<byte> ownerKeyHash)
    {
        if (seed is null)
        {
            return;
        }

        byte[] message = [.. "file-key"u8, .. userKeyHash, .. ownerKeyHash];
        fileKey = HMACSHA256.HashData(seed, message);
    }

    /// <summary>Values read from <paramref name="source"/> in the documented order (see the type remarks).</summary>
    public static EncryptionRandomness Drawn(RandomNumberGenerator source)
    {
        ArgumentNullException.ThrowIfNull(source);
        byte[] fileKey = Draw(source, 32);
        byte[] userSalts = Draw(source, 16);
        byte[] ownerSalts = Draw(source, 16);
        byte[] permsBytes = Draw(source, 4);
        return new(fileKey, userSalts, ownerSalts, permsBytes, seed: null, source);
    }

    /// <summary>
    /// The 16-byte IV for the <paramref name="ordinal"/>-th string or stream of object
    /// <paramref name="objectNumber"/>. Derived values depend only on those numbers; drawn values are
    /// the next 16 bytes of the source, so IVs must be asked for in writing order.
    /// </summary>
    public byte[] Iv(int objectNumber, int ordinal)
    {
        if (source is not null)
        {
            return Draw(source, 16);
        }

        Span<byte> message = stackalloc byte[10];
        "iv"u8.CopyTo(message);
        BinaryPrimitives.WriteInt32LittleEndian(message[2..], objectNumber);
        BinaryPrimitives.WriteInt32LittleEndian(message[6..], ordinal);
        return HMACSHA256.HashData(FileKey, message)[..16];
    }

    private static byte[] Label(ReadOnlySpan<byte> seed, string label, int length) =>
        HMACSHA256.HashData(seed, Encoding.ASCII.GetBytes(label))[..length];

    private static byte[] Draw(RandomNumberGenerator source, int length)
    {
        byte[] bytes = new byte[length];
        source.GetBytes(bytes);
        return bytes;
    }

    private static void AppendInt(IncrementalHash hash, int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        hash.AppendData(bytes);
    }
}
