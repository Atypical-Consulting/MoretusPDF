using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;

namespace MoretusPDF.Pdf.Security;

/// <summary>
/// The standard security handler, revision 6 (AES-256, ISO 32000-2 §7.6.4): derives /U, /UE, /O, /OE
/// and /Perms from the passwords, writes the /Encrypt dictionary, and encrypts strings and streams
/// (IV ‖ AES-256-CBC with PKCS#7 padding, one IV per string or stream).
/// </summary>
internal sealed class StandardSecurityHandler
{
    /// <summary>
    /// The catalog entry an R6 file carries (the Adobe extension level 8 of PDF 1.7, as qpdf writes it),
    /// with a leading space like the other catalog entries.
    /// </summary>
    public const string CatalogEntry = " /Extensions << /ADBE << /BaseVersion /1.7 /ExtensionLevel 8 >> >>";

    private const int AllowedBits = (1 << 2) | (1 << 3) | (1 << 4) | (1 << 5) | (1 << 8) | (1 << 10) | (1 << 11);

    private readonly EncryptionRandomness randomness;

    private readonly Dictionary<int, int> ordinals = [];

    /// <summary>
    /// A handler for <paramref name="options"/>. <paramref name="contentHash"/> is the SHA-256 of the
    /// unencrypted object bodies in object order; it seeds the derived values when
    /// <see cref="EncryptionOptions.Randomness"/> is null, and is ignored otherwise.
    /// </summary>
    /// <exception cref="ArgumentException">Both passwords are empty, or one holds a character SASLprep prohibits.</exception>
    /// <exception cref="NotSupportedException">A non-ASCII password on a runtime without normalisation data.</exception>
    public StandardSecurityHandler(EncryptionOptions options, ReadOnlySpan<byte> contentHash)
    {
        (byte[] user, byte[] owner) = PreparePasswords(options);
        Permissions = PermissionFlags(options);
        EncryptMetadata = options.EncryptMetadata;
        randomness = options.Randomness is RandomNumberGenerator source
            ? EncryptionRandomness.Drawn(source)
            : EncryptionRandomness.Derived(EncryptionRandomness.Seed(Permissions, EncryptMetadata, contentHash));

        ReadOnlySpan<byte> zeroIv = stackalloc byte[16];
        byte[] userSalts = randomness.UserSalts;
        byte[] ownerSalts = randomness.OwnerSalts;
        U = [.. Hash(user, userSalts.AsSpan(0, 8), []), .. userSalts];
        O = [.. Hash(owner, ownerSalts.AsSpan(0, 8), U), .. ownerSalts];
        byte[] userKey = Hash(user, userSalts.AsSpan(8), []);
        byte[] ownerKey = Hash(owner, ownerSalts.AsSpan(8), U);
        randomness.DeriveFileKey(userKey, ownerKey);
        UE = AesCipher.EncryptCbc(userKey, zeroIv, FileKey, pad: false);
        OE = AesCipher.EncryptCbc(ownerKey, zeroIv, FileKey, pad: false);

        byte[] perms = new byte[16];
        BinaryPrimitives.WriteInt32LittleEndian(perms, Permissions);
        perms.AsSpan(4, 4).Fill(0xFF);
        perms[8] = EncryptMetadata ? (byte)'T' : (byte)'F';
        "adb"u8.CopyTo(perms.AsSpan(9));
        randomness.PermsBytes.CopyTo(perms.AsSpan(12));
        Perms = AesCipher.EncryptEcbBlock(FileKey, perms);
    }

    /// <summary>The /P value (ISO 32000-2 Table 22).</summary>
    public int Permissions { get; }

    /// <summary>False when /Type /Metadata streams stay in clear.</summary>
    public bool EncryptMetadata { get; }

    /// <summary>The 32-byte file encryption key.</summary>
    public byte[] FileKey => randomness.FileKey;

    /// <summary>/U: 32-byte hash, user validation salt, user key salt (48 bytes).</summary>
    public byte[] U { get; }

    /// <summary>/UE: the file key encrypted under the user password (32 bytes).</summary>
    public byte[] UE { get; }

    /// <summary>/O: 32-byte hash, owner validation salt, owner key salt (48 bytes).</summary>
    public byte[] O { get; }

    /// <summary>/OE: the file key encrypted under the owner password (32 bytes).</summary>
    public byte[] OE { get; }

    /// <summary>/Perms: the permissions encrypted under the file key (16 bytes).</summary>
    public byte[] Perms { get; }

    /// <summary>
    /// The prepared (SASLprep, UTF-8, at most 127 bytes) user and owner passwords. An empty owner
    /// password takes the user password.
    /// </summary>
    /// <exception cref="ArgumentException">Both passwords are empty, or one holds a character SASLprep prohibits.</exception>
    /// <exception cref="NotSupportedException">A non-ASCII password on a runtime without normalisation data.</exception>
    public static (byte[] User, byte[] Owner) PreparePasswords(EncryptionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        byte[] user = Prepared(options.UserPassword, "user");
        byte[] owner = Prepared(options.OwnerPassword, "owner");
        if (owner.Length == 0)
        {
            owner = user;
        }

        if (owner.Length == 0)
        {
            throw new ArgumentException("Encryption needs a user password or an owner password; both are empty.", nameof(options));
        }

        return (user, owner);

        static byte[] Prepared(string? password, string role)
        {
            byte[] prepared = SaslPrep.Prepare(password ?? string.Empty);
            if (prepared.Length == 0 && !string.IsNullOrEmpty(password))
            {
                throw new ArgumentException(
                    $"The {role} password holds only characters SASLprep (RFC 4013) removes, so it would be empty.",
                    nameof(options));
            }

            return prepared;
        }
    }

    /// <summary>
    /// /P for the flags (ISO 32000-2 Table 22): printing sets bits 3 and 12, modification bit 4, content
    /// extraction bit 5, annotations bit 6, form filling bit 9, assembly bit 11. Bit 10 and the reserved
    /// bits 7, 8 and 13 to 32 are always set; bits 1 and 2 are always clear. All allowed is -4, none -3392.
    /// </summary>
    public static int PermissionFlags(EncryptionOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        int p = ~3 & ~AllowedBits;
        p |= options.AllowPrinting ? Bit(3) | Bit(12) : 0;
        p |= options.AllowModification ? Bit(4) : 0;
        p |= options.AllowContentExtraction ? Bit(5) : 0;
        p |= options.AllowAnnotation ? Bit(6) : 0;
        p |= options.AllowFillingForms ? Bit(9) : 0;
        p |= options.AllowAssembly ? Bit(11) : 0;
        return p;

        static int Bit(int position) => 1 << (position - 1);
    }

    /// <summary>
    /// The hash of ISO 32000-2 Algorithm 2.B for <paramref name="password"/> (prepared), an 8-byte
    /// <paramref name="salt"/> and <paramref name="userKey"/> (the 48-byte /U for owner hashes, empty for
    /// user hashes): 32 bytes.
    /// </summary>
    public static byte[] Hash(ReadOnlySpan<byte> password, ReadOnlySpan<byte> salt, ReadOnlySpan<byte> userKey)
    {
        byte[] k = SHA256.HashData([.. password, .. salt, .. userKey]);
        for (int round = 1; ; round++)
        {
            int blockLength = password.Length + k.Length + userKey.Length;
            byte[] k1 = new byte[blockLength * 64];
            password.CopyTo(k1);
            k.CopyTo(k1, password.Length);
            userKey.CopyTo(k1.AsSpan(password.Length + k.Length));
            for (int copy = 1; copy < 64; copy++)
            {
                Buffer.BlockCopy(k1, 0, k1, copy * blockLength, blockLength);
            }

            byte[] e = AesCipher.EncryptCbc(k.AsSpan(0, 16), k.AsSpan(16, 16), k1, pad: false);

            // The first 16 bytes of E as a big-endian number, modulo 3: 256 ≡ 1 (mod 3), so the byte sum.
            int sum = 0;
            foreach (byte b in e.AsSpan(0, 16))
            {
                sum += b;
            }

            k = (sum % 3) switch
            {
                0 => SHA256.HashData(e),
                1 => SHA384.HashData(e),
                _ => SHA512.HashData(e),
            };

            if (round >= 64 && e[^1] <= round - 32)
            {
                return k[..32];
            }
        }
    }

    /// <summary>The /Encrypt dictionary (itself never encrypted).</summary>
    public string EncryptDictionary() => string.Create(
        CultureInfo.InvariantCulture,
        $"<< /Filter /Standard /V 5 /R 6 /Length 256 /CF << /StdCF << /AuthEvent /DocOpen /CFM /AESV3 /Length 32 >> >> /StmF /StdCF /StrF /StdCF /O <{Convert.ToHexString(O)}> /U <{Convert.ToHexString(U)}> /OE <{Convert.ToHexString(OE)}> /UE <{Convert.ToHexString(UE)}> /P {Permissions} /Perms <{Convert.ToHexString(Perms)}> /EncryptMetadata {(EncryptMetadata ? "true" : "false")} >>");

    /// <summary>
    /// Encrypts one string or stream payload of object <paramref name="objectNumber"/>: the IV, then
    /// AES-256-CBC with PKCS#7 padding. Calls for the same object are numbered 0, 1, 2… in call order
    /// (the IV ordinal), so the strings and streams of an object must be encrypted in writing order;
    /// with derived randomness the order across objects does not matter.
    /// </summary>
    public byte[] Encrypt(int objectNumber, ReadOnlySpan<byte> plain)
    {
        int ordinal = ordinals.GetValueOrDefault(objectNumber);
        ordinals[objectNumber] = ordinal + 1;
        byte[] iv = randomness.Iv(objectNumber, ordinal);
        return [.. iv, .. AesCipher.EncryptCbc(FileKey, iv, plain, pad: true)];
    }
}
