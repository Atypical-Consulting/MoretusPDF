using System.Globalization;
using System.Text;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>The text does not fit the largest QR code this encoder makes. The message is meant for the end user.</summary>
public sealed class QrCapacityException : Exception
{
    public QrCapacityException()
    {
    }

    public QrCapacityException(string message)
        : base(message)
    {
    }

    public QrCapacityException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// A QR code (ISO/IEC 18004 model 2) made by an own managed encoder, no dependency: byte mode (the text as UTF-8), error
/// correction level M, versions 1 to 10 (21 to 57 modules wide, up to 213 bytes), the best of the eight masks. Pure and
/// deterministic. <see cref="ToSvg"/> draws it as one vector path, so it is crisp at any size.
/// </summary>
public sealed class QrCode
{
    /// <summary>The largest version the encoder makes.</summary>
    public const int MaxVersion = 10;

    /// <summary>The quiet zone the standard asks for, in modules.</summary>
    public const int QuietZone = 4;

    // Error-correction codewords per block, and number of blocks, at level M, for versions 1 to 10.
    private static readonly int[] EccPerBlock = [10, 16, 26, 18, 24, 16, 18, 22, 22, 26];
    private static readonly int[] BlockCount = [1, 1, 1, 2, 2, 4, 4, 4, 5, 5];

    private static readonly int[][] AlignmentCentres =
    [
        [], [6, 18], [6, 22], [6, 26], [6, 30], [6, 34], [6, 22, 38], [6, 24, 42], [6, 26, 46], [6, 28, 50],
    ];

    private readonly bool[] dark;
    private readonly bool[] reserved;

    private QrCode(int version)
    {
        Version = version;
        Size = (version * 4) + 17;
        dark = new bool[Size * Size];
        reserved = new bool[Size * Size];
    }

    /// <summary>The version, 1 to <see cref="MaxVersion"/>.</summary>
    public int Version { get; }

    /// <summary>The width and the height, in modules (quiet zone not included).</summary>
    public int Size { get; }

    /// <summary>The mask pattern chosen, 0 to 7.</summary>
    public int Mask { get; private set; }

    /// <summary>True when the module at column <paramref name="x"/>, row <paramref name="y"/> is dark.</summary>
    public bool this[int x, int y]
    {
        get
        {
            if (x < 0 || x >= Size || y < 0 || y >= Size)
            {
                throw new ArgumentOutOfRangeException(nameof(x), "The module is outside the code.");
            }

            return dark[(y * Size) + x];
        }
    }

    /// <summary>The most bytes of UTF-8 a code of <paramref name="version"/> holds.</summary>
    public static int Capacity(int version)
    {
        CheckVersion(version);
        return DataCodewordCount(version) - (version < 10 ? 2 : 3);
    }

    /// <summary>The most bytes of UTF-8 any code made here holds.</summary>
    public static int MaxBytes => Capacity(MaxVersion);

    /// <summary>Makes the smallest code that holds <paramref name="text"/>.</summary>
    /// <exception cref="QrCapacityException">The text is longer than <see cref="MaxBytes"/> bytes of UTF-8.</exception>
    public static QrCode Encode(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        for (int version = 1; version <= MaxVersion; version++)
        {
            if (bytes.Length <= Capacity(version))
            {
                return Build(version, bytes);
            }
        }

        throw new QrCapacityException(string.Create(CultureInfo.InvariantCulture, $"This text is {bytes.Length} bytes long: a QR code here holds {MaxBytes} at most."));
    }

    /// <summary>Like <see cref="Encode"/>, but gives null instead of throwing when the text is too long.</summary>
    public static QrCode? TryEncode(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Encoding.UTF8.GetByteCount(text) <= MaxBytes ? Encode(text) : null;
    }

    /// <summary>
    /// The code as an SVG document: one white square and one path of dark rectangles (a run of dark modules in a row is one
    /// rectangle), with a quiet zone of <paramref name="quietZone"/> modules around it. One unit is one module.
    /// </summary>
    public string ToSvg(int quietZone = QuietZone)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(quietZone);
        int total = Size + (2 * quietZone);
        StringBuilder path = new();
        for (int y = 0; y < Size; y++)
        {
            int x = 0;
            while (x < Size)
            {
                if (!dark[(y * Size) + x])
                {
                    x++;
                    continue;
                }

                int start = x;
                while (x < Size && dark[(y * Size) + x])
                {
                    x++;
                }

                path.Append(CultureInfo.InvariantCulture, $"M{start + quietZone} {y + quietZone}h{x - start}v1h-{x - start}z");
            }
        }

        return string.Create(CultureInfo.InvariantCulture,
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{total}\" height=\"{total}\" viewBox=\"0 0 {total} {total}\"><rect width=\"{total}\" height=\"{total}\" fill=\"#ffffff\"/><path fill=\"#000000\" d=\"{path}\"/></svg>");
    }

    private static void CheckVersion(int version)
    {
        if (version < 1 || version > MaxVersion)
        {
            throw new ArgumentOutOfRangeException(nameof(version), "The version is 1 to 10.");
        }
    }

    private static int RawModuleCount(int version)
    {
        int result = ((((16 * version) + 128) * version) + 64);
        if (version >= 2)
        {
            int alignment = (version / 7) + 2;
            result -= ((((25 * alignment) - 10) * alignment) - 55);
            if (version >= 7)
            {
                result -= 36;
            }
        }

        return result;
    }

    private static int RawCodewordCount(int version) => RawModuleCount(version) / 8;

    private static int DataCodewordCount(int version) => RawCodewordCount(version) - (EccPerBlock[version - 1] * BlockCount[version - 1]);

    private static QrCode Build(int version, byte[] text)
    {
        QrCode code = new(version);
        code.DrawFunctionPatterns();
        code.DrawCodewords(Interleave(version, DataCodewords(version, text)));

        int best = 0;
        int bestPenalty = int.MaxValue;
        for (int mask = 0; mask < 8; mask++)
        {
            code.ApplyMask(mask);
            code.DrawFormatBits(mask);
            int penalty = code.Penalty();
            if (penalty < bestPenalty)
            {
                best = mask;
                bestPenalty = penalty;
            }

            code.ApplyMask(mask); // the same XOR again takes it off
        }

        code.ApplyMask(best);
        code.DrawFormatBits(best);
        code.Mask = best;
        return code;
    }

    private static byte[] DataCodewords(int version, byte[] text)
    {
        List<bool> bits = [];
        Append(bits, 0b0100, 4); // byte mode
        Append(bits, text.Length, version < 10 ? 8 : 16);
        foreach (byte value in text)
        {
            Append(bits, value, 8);
        }

        int capacity = DataCodewordCount(version) * 8;
        Append(bits, 0, Math.Min(4, capacity - bits.Count));
        Append(bits, 0, (8 - (bits.Count % 8)) % 8);
        for (int pad = 0xEC; bits.Count < capacity; pad ^= 0xEC ^ 0x11)
        {
            Append(bits, pad, 8);
        }

        byte[] words = new byte[bits.Count / 8];
        for (int i = 0; i < bits.Count; i++)
        {
            if (bits[i])
            {
                words[i / 8] |= (byte)(0x80 >> (i % 8));
            }
        }

        return words;
    }

    private static void Append(List<bool> bits, int value, int count)
    {
        for (int i = count - 1; i >= 0; i--)
        {
            bits.Add(((value >> i) & 1) != 0);
        }
    }

    /// <summary>Splits the data into blocks, adds the error correction to each, and interleaves them.</summary>
    private static byte[] Interleave(int version, byte[] data)
    {
        int blocks = BlockCount[version - 1];
        int eccLength = EccPerBlock[version - 1];
        int raw = RawCodewordCount(version);
        int shortBlocks = blocks - (raw % blocks);
        int shortLength = raw / blocks;
        byte[] divisor = ReedSolomonDivisor(eccLength);

        List<byte[]> dataBlocks = [];
        List<byte[]> eccBlocks = [];
        int offset = 0;
        for (int i = 0; i < blocks; i++)
        {
            int length = shortLength - eccLength + (i < shortBlocks ? 0 : 1);
            byte[] block = data[offset..(offset + length)];
            offset += length;
            dataBlocks.Add(block);
            eccBlocks.Add(ReedSolomonRemainder(block, divisor));
        }

        List<byte> result = new(raw);
        for (int column = 0; column <= shortLength - eccLength; column++)
        {
            foreach (byte[] block in dataBlocks.Where(block => column < block.Length))
            {
                result.Add(block[column]);
            }
        }

        for (int column = 0; column < eccLength; column++)
        {
            foreach (byte[] block in eccBlocks)
            {
                result.Add(block[column]);
            }
        }

        return [.. result];
    }

    private static byte Multiply(int x, int y)
    {
        // Russian-peasant multiplication in GF(2^8) modulo x^8 + x^4 + x^3 + x^2 + 1.
        int z = 0;
        for (int i = 7; i >= 0; i--)
        {
            z = (z << 1) ^ ((z >> 7) * 0x11D);
            z ^= ((y >> i) & 1) * x;
        }

        return (byte)z;
    }

    private static byte[] ReedSolomonDivisor(int degree)
    {
        byte[] result = new byte[degree];
        result[degree - 1] = 1;
        int root = 1;
        for (int i = 0; i < degree; i++)
        {
            for (int j = 0; j < degree; j++)
            {
                result[j] = Multiply(result[j], root);
                if (j + 1 < degree)
                {
                    result[j] ^= result[j + 1];
                }
            }

            root = Multiply(root, 0x02);
        }

        return result;
    }

    private static byte[] ReedSolomonRemainder(byte[] data, byte[] divisor)
    {
        byte[] result = new byte[divisor.Length];
        foreach (byte value in data)
        {
            byte factor = (byte)(value ^ result[0]);
            Array.Copy(result, 1, result, 0, result.Length - 1);
            result[^1] = 0;
            for (int i = 0; i < result.Length; i++)
            {
                result[i] ^= Multiply(divisor[i], factor);
            }
        }

        return result;
    }

    private void Set(int x, int y, bool value)
    {
        if (x >= 0 && x < Size && y >= 0 && y < Size)
        {
            dark[(y * Size) + x] = value;
            reserved[(y * Size) + x] = true;
        }
    }

    private void DrawFunctionPatterns()
    {
        for (int i = 0; i < Size; i++)
        {
            Set(6, i, i % 2 == 0);
            Set(i, 6, i % 2 == 0);
        }

        DrawFinder(3, 3);
        DrawFinder(Size - 4, 3);
        DrawFinder(3, Size - 4);

        int[] centres = AlignmentCentres[Version - 1];
        for (int i = 0; i < centres.Length; i++)
        {
            for (int j = 0; j < centres.Length; j++)
            {
                bool onFinder = (i == 0 && j == 0) || (i == 0 && j == centres.Length - 1) || (i == centres.Length - 1 && j == 0);
                if (!onFinder)
                {
                    DrawAlignment(centres[i], centres[j]);
                }
            }
        }

        DrawFormatBits(0); // reserves the cells; the real bits come once the mask is known
        DrawVersionBits();
    }

    private void DrawFinder(int centreX, int centreY)
    {
        for (int dy = -4; dy <= 4; dy++)
        {
            for (int dx = -4; dx <= 4; dx++)
            {
                int distance = Math.Max(Math.Abs(dx), Math.Abs(dy));
                Set(centreX + dx, centreY + dy, distance != 2 && distance != 4);
            }
        }
    }

    private void DrawAlignment(int centreX, int centreY)
    {
        for (int dy = -2; dy <= 2; dy++)
        {
            for (int dx = -2; dx <= 2; dx++)
            {
                Set(centreX + dx, centreY + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
            }
        }
    }

    private void DrawFormatBits(int mask)
    {
        // Level M is 00; BCH(15,5) with generator 0x537, then the fixed mask 0x5412.
        int data = mask; // (00 << 3) | mask
        int remainder = data;
        for (int i = 0; i < 10; i++)
        {
            remainder = (remainder << 1) ^ ((remainder >> 9) * 0x537);
        }

        int bits = ((data << 10) | remainder) ^ 0x5412;
        static bool Bit(int value, int index) => ((value >> index) & 1) != 0;

        for (int i = 0; i <= 5; i++)
        {
            Set(8, i, Bit(bits, i));
        }

        Set(8, 7, Bit(bits, 6));
        Set(8, 8, Bit(bits, 7));
        Set(7, 8, Bit(bits, 8));
        for (int i = 9; i < 15; i++)
        {
            Set(14 - i, 8, Bit(bits, i));
        }

        for (int i = 0; i < 8; i++)
        {
            Set(Size - 1 - i, 8, Bit(bits, i));
        }

        for (int i = 8; i < 15; i++)
        {
            Set(8, Size - 15 + i, Bit(bits, i));
        }

        Set(8, Size - 8, true); // the always-dark module
    }

    private void DrawVersionBits()
    {
        if (Version < 7)
        {
            return;
        }

        int remainder = Version;
        for (int i = 0; i < 12; i++)
        {
            remainder = (remainder << 1) ^ ((remainder >> 11) * 0x1F25);
        }

        int bits = (Version << 12) | remainder;
        for (int i = 0; i < 18; i++)
        {
            bool bit = ((bits >> i) & 1) != 0;
            int a = Size - 11 + (i % 3);
            int b = i / 3;
            Set(a, b, bit);
            Set(b, a, bit);
        }
    }

    private void DrawCodewords(byte[] data)
    {
        int index = 0;
        int totalBits = data.Length * 8;
        for (int right = Size - 1; right >= 1; right -= 2)
        {
            if (right == 6)
            {
                right = 5; // the vertical timing column is skipped
            }

            for (int vertical = 0; vertical < Size; vertical++)
            {
                for (int j = 0; j < 2; j++)
                {
                    int x = right - j;
                    bool upward = ((right + 1) & 2) == 0;
                    int y = upward ? Size - 1 - vertical : vertical;
                    if (!reserved[(y * Size) + x] && index < totalBits)
                    {
                        dark[(y * Size) + x] = ((data[index >> 3] >> (7 - (index & 7))) & 1) != 0;
                        index++;
                    }
                }
            }
        }
    }

    private void ApplyMask(int mask)
    {
        for (int y = 0; y < Size; y++)
        {
            for (int x = 0; x < Size; x++)
            {
                bool invert = mask switch
                {
                    0 => (x + y) % 2 == 0,
                    1 => y % 2 == 0,
                    2 => x % 3 == 0,
                    3 => (x + y) % 3 == 0,
                    4 => ((x / 3) + (y / 2)) % 2 == 0,
                    5 => ((x * y) % 2) + ((x * y) % 3) == 0,
                    6 => ((((x * y) % 2) + ((x * y) % 3)) % 2) == 0,
                    _ => ((((x + y) % 2) + ((x * y) % 3)) % 2) == 0,
                };
                if (invert && !reserved[(y * Size) + x])
                {
                    dark[(y * Size) + x] = !dark[(y * Size) + x];
                }
            }
        }
    }

    /// <summary>The four penalty rules of the standard; the lowest total picks the mask.</summary>
    private int Penalty()
    {
        int result = 0;

        // Rule 1: runs of five or more modules of one colour, in rows and columns. Rule 3: the 1:1:3:1:1 finder shape with four light modules beside it.
        for (int axis = 0; axis < 2; axis++)
        {
            for (int a = 0; a < Size; a++)
            {
                int run = 1;
                for (int b = 1; b < Size; b++)
                {
                    if (At(axis, a, b) == At(axis, a, b - 1))
                    {
                        run++;
                        continue;
                    }

                    result += run >= 5 ? run - 2 : 0;
                    run = 1;
                }

                result += run >= 5 ? run - 2 : 0;
                for (int b = 0; b + 11 <= Size; b++)
                {
                    if (Matches(axis, a, b, true) || Matches(axis, a, b, false))
                    {
                        result += 40;
                    }
                }
            }
        }

        // Rule 2: 2 x 2 blocks of one colour.
        for (int y = 0; y + 1 < Size; y++)
        {
            for (int x = 0; x + 1 < Size; x++)
            {
                bool colour = dark[(y * Size) + x];
                if (colour == dark[(y * Size) + x + 1] && colour == dark[((y + 1) * Size) + x] && colour == dark[((y + 1) * Size) + x + 1])
                {
                    result += 3;
                }
            }
        }

        // Rule 4: the share of dark modules away from one half.
        int darkCount = dark.Count(module => module);
        int total = Size * Size;
        int steps = (int)Math.Ceiling(Math.Abs((darkCount * 20) - (total * 10)) / (double)total) - 1;
        return result + (Math.Max(steps, 0) * 10);
    }

    private bool At(int axis, int a, int b) => axis == 0 ? dark[(a * Size) + b] : dark[(b * Size) + a];

    private bool Matches(int axis, int a, int start, bool lightFirst)
    {
        // 0000 1011101 or 1011101 0000, as dark = true.
        bool[] pattern = lightFirst
            ? [false, false, false, false, true, false, true, true, true, false, true]
            : [true, false, true, true, true, false, true, false, false, false, false];
        for (int i = 0; i < pattern.Length; i++)
        {
            if (At(axis, a, start + i) != pattern[i])
            {
                return false;
            }
        }

        return true;
    }
}
