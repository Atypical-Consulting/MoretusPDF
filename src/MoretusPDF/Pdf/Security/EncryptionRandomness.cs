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
/// (<see cref="Seed"/>), so the same document, passwords and permissions give the same bytes. The file
/// key, salts and /Perms bytes are <c>HMAC-SHA256(seed, label)</c> truncated, with the labels
/// <c>"file-key"</c> (32 bytes), <c>"u-salts"</c> (16), <c>"o-salts"</c> (16) and <c>"perms"</c> (4).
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
    private const string SeedDomain = "MoretusPDF/StandardSecurityHandler/R6/v1";

    private readonly RandomNumberGenerator? source;

    private EncryptionRandomness(byte[] fileKey, byte[] userSalts, byte[] ownerSalts, byte[] permsBytes, RandomNumberGenerator? source)
    {
        FileKey = fileKey;
        UserSalts = userSalts;
        OwnerSalts = ownerSalts;
        PermsBytes = permsBytes;
        this.source = source;
    }

    /// <summary>The 32-byte file encryption key.</summary>
    public byte[] FileKey { get; }

    /// <summary>The user validation salt (bytes 0 to 7) then the user key salt (8 to 15).</summary>
    public byte[] UserSalts { get; }

    /// <summary>The owner validation salt (bytes 0 to 7) then the owner key salt (8 to 15).</summary>
    public byte[] OwnerSalts { get; }

    /// <summary>The 4 random bytes that end the /Perms plaintext.</summary>
    public byte[] PermsBytes { get; }

    /// <summary>
    /// The seed of the derived values: SHA-256 of a domain tag, the prepared user and owner passwords
    /// (each preceded by its length as a 32-bit little-endian number), /P (32-bit little-endian),
    /// <paramref name="encryptMetadata"/> (one byte) and <paramref name="contentHash"/>, the SHA-256 of
    /// the unencrypted object bodies in object order.
    /// </summary>
    public static byte[] Seed(ReadOnlySpan<byte> userPassword, ReadOnlySpan<byte> ownerPassword, int permissions, bool encryptMetadata, ReadOnlySpan<byte> contentHash)
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.ASCII.GetBytes(SeedDomain));
        AppendInt(hash, userPassword.Length);
        hash.AppendData(userPassword);
        AppendInt(hash, ownerPassword.Length);
        hash.AppendData(ownerPassword);
        AppendInt(hash, permissions);
        hash.AppendData([encryptMetadata ? (byte)1 : (byte)0]);
        hash.AppendData(contentHash);
        return hash.GetHashAndReset();
    }

    /// <summary>Values derived from <paramref name="seed"/> by HMAC-SHA256 (see the type remarks).</summary>
    public static EncryptionRandomness Derived(ReadOnlySpan<byte> seed) =>
        new(Label(seed, "file-key", 32), Label(seed, "u-salts", 16), Label(seed, "o-salts", 16), Label(seed, "perms", 4), source: null);

    /// <summary>Values read from <paramref name="source"/> in the documented order (see the type remarks).</summary>
    public static EncryptionRandomness Drawn(RandomNumberGenerator source)
    {
        ArgumentNullException.ThrowIfNull(source);
        byte[] fileKey = Draw(source, 32);
        byte[] userSalts = Draw(source, 16);
        byte[] ownerSalts = Draw(source, 16);
        byte[] permsBytes = Draw(source, 4);
        return new(fileKey, userSalts, ownerSalts, permsBytes, source);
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
