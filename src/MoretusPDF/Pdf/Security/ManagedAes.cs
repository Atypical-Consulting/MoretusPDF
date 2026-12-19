using System.Buffers.Binary;
using System.Numerics;

namespace MoretusPDF.Pdf.Security;

/// <summary>
/// Encrypt-only AES (FIPS-197) for 128-, 192- and 256-bit keys, with CBC (SP 800-38A) and a single
/// ECB block on top. It is table-based and therefore NOT constant-time: lookups depend on key and
/// data, so it can leak through cache timing. <see cref="AesCipher"/> uses it only where the platform
/// has no AES (browser-wasm); everywhere else the platform <c>Aes</c> runs, and both give the same bytes.
/// </summary>
internal sealed class ManagedAes
{
    private const int BlockSize = 16;

    private static readonly uint[] Te = BuildTable();

    private readonly uint[] roundKeys;
    private readonly int rounds;

    /// <summary>Expands <paramref name="key"/> (16, 24 or 32 bytes) into the round keys.</summary>
    public ManagedAes(ReadOnlySpan<byte> key)
    {
        if (key.Length is not (16 or 24 or 32))
        {
            throw new ArgumentException("An AES key is 16, 24 or 32 bytes long.", nameof(key));
        }

        int nk = key.Length / 4;
        rounds = nk + 6;
        roundKeys = new uint[4 * (rounds + 1)];
        for (int i = 0; i < nk; i++)
        {
            roundKeys[i] = BinaryPrimitives.ReadUInt32BigEndian(key[(4 * i)..]);
        }

        uint rcon = 1;
        for (int i = nk; i < roundKeys.Length; i++)
        {
            uint temp = roundKeys[i - 1];
            if (i % nk == 0)
            {
                temp = SubWord(BitOperations.RotateLeft(temp, 8)) ^ (rcon << 24);
                rcon = Double(rcon);
            }
            else if (nk > 6 && i % nk == 4)
            {
                temp = SubWord(temp);
            }

            roundKeys[i] = roundKeys[i - nk] ^ temp;
        }
    }

    /// <summary>Encrypts one 16-byte block; <paramref name="output"/> may be the same memory as <paramref name="input"/>.</summary>
    public void EncryptBlock(ReadOnlySpan<byte> input, Span<byte> output)
    {
        uint s0 = BinaryPrimitives.ReadUInt32BigEndian(input) ^ roundKeys[0];
        uint s1 = BinaryPrimitives.ReadUInt32BigEndian(input[4..]) ^ roundKeys[1];
        uint s2 = BinaryPrimitives.ReadUInt32BigEndian(input[8..]) ^ roundKeys[2];
        uint s3 = BinaryPrimitives.ReadUInt32BigEndian(input[12..]) ^ roundKeys[3];

        int k = 4;
        for (int round = 1; round < rounds; round++, k += 4)
        {
            uint t0 = Mix(s0, s1, s2, s3) ^ roundKeys[k];
            uint t1 = Mix(s1, s2, s3, s0) ^ roundKeys[k + 1];
            uint t2 = Mix(s2, s3, s0, s1) ^ roundKeys[k + 2];
            uint t3 = Mix(s3, s0, s1, s2) ^ roundKeys[k + 3];
            (s0, s1, s2, s3) = (t0, t1, t2, t3);
        }

        BinaryPrimitives.WriteUInt32BigEndian(output, Last(s0, s1, s2, s3) ^ roundKeys[k]);
        BinaryPrimitives.WriteUInt32BigEndian(output[4..], Last(s1, s2, s3, s0) ^ roundKeys[k + 1]);
        BinaryPrimitives.WriteUInt32BigEndian(output[8..], Last(s2, s3, s0, s1) ^ roundKeys[k + 2]);
        BinaryPrimitives.WriteUInt32BigEndian(output[12..], Last(s3, s0, s1, s2) ^ roundKeys[k + 3]);
    }

    /// <summary>
    /// CBC encryption of <paramref name="data"/> under <paramref name="iv"/>. With <paramref name="pad"/>
    /// PKCS#7 padding is added (always 1 to 16 bytes); without, the length must be a multiple of 16.
    /// The IV is not part of the result.
    /// </summary>
    public byte[] EncryptCbc(ReadOnlySpan<byte> iv, ReadOnlySpan<byte> data, bool pad)
    {
        if (iv.Length != BlockSize)
        {
            throw new ArgumentException("An AES IV is 16 bytes long.", nameof(iv));
        }

        if (!pad && data.Length % BlockSize != 0)
        {
            throw new ArgumentException("Without padding the data length must be a multiple of 16.", nameof(data));
        }

        byte[] output = new byte[pad ? (data.Length / BlockSize + 1) * BlockSize : data.Length];
        data.CopyTo(output);
        output.AsSpan(data.Length).Fill((byte)(output.Length - data.Length));

        ReadOnlySpan<byte> previous = iv;
        for (int offset = 0; offset < output.Length; offset += BlockSize)
        {
            Span<byte> block = output.AsSpan(offset, BlockSize);
            for (int i = 0; i < BlockSize; i++)
            {
                block[i] ^= previous[i];
            }

            EncryptBlock(block, block);
            previous = block;
        }

        return output;
    }

    /// <summary>ECB encryption of exactly one 16-byte block.</summary>
    public byte[] EncryptEcbBlock(ReadOnlySpan<byte> block)
    {
        if (block.Length != BlockSize)
        {
            throw new ArgumentException("An AES block is 16 bytes long.", nameof(block));
        }

        byte[] output = new byte[BlockSize];
        EncryptBlock(block, output);
        return output;
    }

    // One round column: SubBytes, ShiftRows and MixColumns through Te and its byte rotations.
    private static uint Mix(uint a, uint b, uint c, uint d) =>
        Te[a >> 24]
        ^ BitOperations.RotateRight(Te[(b >> 16) & 0xFF], 8)
        ^ BitOperations.RotateRight(Te[(c >> 8) & 0xFF], 16)
        ^ BitOperations.RotateRight(Te[d & 0xFF], 24);

    // The last round has no MixColumns: SubBytes and ShiftRows only.
    private static uint Last(uint a, uint b, uint c, uint d) =>
        ((uint)SBox[(int)(a >> 24)] << 24)
        | ((uint)SBox[(int)((b >> 16) & 0xFF)] << 16)
        | ((uint)SBox[(int)((c >> 8) & 0xFF)] << 8)
        | SBox[(int)(d & 0xFF)];

    private static uint SubWord(uint word) => Last(word, word, word, word);

    // Multiplication by x in GF(2^8) of the low byte.
    private static uint Double(uint value) => ((value << 1) ^ ((value & 0x80) != 0 ? 0x1Bu : 0u)) & 0xFF;

    // Te[x] is the MixColumns column (2s, s, s, 3s) of s = SBox[x].
    private static uint[] BuildTable()
    {
        uint[] table = new uint[256];
        for (int x = 0; x < 256; x++)
        {
            uint s = SBox[x];
            uint s2 = Double(s);
            table[x] = (s2 << 24) | (s << 16) | (s << 8) | (s2 ^ s);
        }

        return table;
    }

    private static ReadOnlySpan<byte> SBox =>
    [
        0x63, 0x7C, 0x77, 0x7B, 0xF2, 0x6B, 0x6F, 0xC5, 0x30, 0x01, 0x67, 0x2B, 0xFE, 0xD7, 0xAB, 0x76,
        0xCA, 0x82, 0xC9, 0x7D, 0xFA, 0x59, 0x47, 0xF0, 0xAD, 0xD4, 0xA2, 0xAF, 0x9C, 0xA4, 0x72, 0xC0,
        0xB7, 0xFD, 0x93, 0x26, 0x36, 0x3F, 0xF7, 0xCC, 0x34, 0xA5, 0xE5, 0xF1, 0x71, 0xD8, 0x31, 0x15,
        0x04, 0xC7, 0x23, 0xC3, 0x18, 0x96, 0x05, 0x9A, 0x07, 0x12, 0x80, 0xE2, 0xEB, 0x27, 0xB2, 0x75,
        0x09, 0x83, 0x2C, 0x1A, 0x1B, 0x6E, 0x5A, 0xA0, 0x52, 0x3B, 0xD6, 0xB3, 0x29, 0xE3, 0x2F, 0x84,
        0x53, 0xD1, 0x00, 0xED, 0x20, 0xFC, 0xB1, 0x5B, 0x6A, 0xCB, 0xBE, 0x39, 0x4A, 0x4C, 0x58, 0xCF,
        0xD0, 0xEF, 0xAA, 0xFB, 0x43, 0x4D, 0x33, 0x85, 0x45, 0xF9, 0x02, 0x7F, 0x50, 0x3C, 0x9F, 0xA8,
        0x51, 0xA3, 0x40, 0x8F, 0x92, 0x9D, 0x38, 0xF5, 0xBC, 0xB6, 0xDA, 0x21, 0x10, 0xFF, 0xF3, 0xD2,
        0xCD, 0x0C, 0x13, 0xEC, 0x5F, 0x97, 0x44, 0x17, 0xC4, 0xA7, 0x7E, 0x3D, 0x64, 0x5D, 0x19, 0x73,
        0x60, 0x81, 0x4F, 0xDC, 0x22, 0x2A, 0x90, 0x88, 0x46, 0xEE, 0xB8, 0x14, 0xDE, 0x5E, 0x0B, 0xDB,
        0xE0, 0x32, 0x3A, 0x0A, 0x49, 0x06, 0x24, 0x5C, 0xC2, 0xD3, 0xAC, 0x62, 0x91, 0x95, 0xE4, 0x79,
        0xE7, 0xC8, 0x37, 0x6D, 0x8D, 0xD5, 0x4E, 0xA9, 0x6C, 0x56, 0xF4, 0xEA, 0x65, 0x7A, 0xAE, 0x08,
        0xBA, 0x78, 0x25, 0x2E, 0x1C, 0xA6, 0xB4, 0xC6, 0xE8, 0xDD, 0x74, 0x1F, 0x4B, 0xBD, 0x8B, 0x8A,
        0x70, 0x3E, 0xB5, 0x66, 0x48, 0x03, 0xF6, 0x0E, 0x61, 0x35, 0x57, 0xB9, 0x86, 0xC1, 0x1D, 0x9E,
        0xE1, 0xF8, 0x98, 0x11, 0x69, 0xD9, 0x8E, 0x94, 0x9B, 0x1E, 0x87, 0xE9, 0xCE, 0x55, 0x28, 0xDF,
        0x8C, 0xA1, 0x89, 0x0D, 0xBF, 0xE6, 0x42, 0x68, 0x41, 0x99, 0x2D, 0x0F, 0xB0, 0x54, 0xBB, 0x16,
    ];
}
