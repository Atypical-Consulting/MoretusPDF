using System.Text;
using MoretusPDF.Demo.Documents.Tools;

namespace MoretusPDF.Demo.Tests.Tools;

/// <summary>
/// The encoder is checked against a decoder written here from the standard, not from the encoder: it reads the format and
/// version information, takes the mask off, walks the modules, checks every Reed-Solomon block and returns the text.
/// </summary>
public sealed class QrCodeTests
{
    // Version 1 to 10 at level M: data codewords, error-correction codewords per block, blocks (ISO/IEC 18004 table 9).
    private static readonly (int Data, int Ecc, int Blocks)[] Table =
    [
        (16, 10, 1), (28, 16, 1), (44, 26, 1), (64, 18, 2), (86, 24, 2), (108, 16, 4), (124, 18, 4), (154, 22, 4), (182, 22, 5), (216, 26, 5),
    ];

    // The 15 format bits of level M with each mask (table C.1 of the standard).
    private static readonly string[] FormatM =
    [
        "101010000010010", "101000100100101", "101111001111100", "101101101001011",
        "100010111111001", "100000011001110", "100111110010111", "100101010100000",
    ];

    [Theory]
    [InlineData("A")]
    [InlineData("HELLO WORLD")]
    [InlineData("https://atypical-consulting.github.io/MoretusPDF/labels")]
    [InlineData("Café crème, 東京 and 🙂")]
    [InlineData("")]
    public void Small_texts_decode_back(string text)
    {
        QrCode code = QrCode.Encode(text);
        Assert.Equal(text, Decode(code));
    }

    [Fact]
    public void Every_version_decodes_back_at_its_full_capacity()
    {
        for (int version = 1; version <= QrCode.MaxVersion; version++)
        {
            string text = string.Concat(Enumerable.Range(0, QrCode.Capacity(version)).Select(i => (char)('a' + ((i * 7) % 26))));
            QrCode code = QrCode.Encode(text);

            Assert.Equal(version, code.Version);
            Assert.Equal((version * 4) + 17, code.Size);
            Assert.Equal(text, Decode(code));
        }
    }

    [Fact]
    public void Capacities_follow_the_standard()
    {
        // Byte mode at level M: 14, 26, 42, 62, 84, 106, 122, 152, 180, 213 (table 7 of the standard).
        Assert.Equal([14, 26, 42, 62, 84, 106, 122, 152, 180, 213], Enumerable.Range(1, 10).Select(QrCode.Capacity));
        Assert.Equal(213, QrCode.MaxBytes);
    }

    [Fact]
    public void Text_over_capacity_is_refused_without_a_crash()
    {
        string tooLong = new('x', QrCode.MaxBytes + 1);

        QrCapacityException exception = Assert.Throws<QrCapacityException>(() => QrCode.Encode(tooLong));
        Assert.Contains("214 bytes", exception.Message, StringComparison.Ordinal);
        Assert.Null(QrCode.TryEncode(tooLong));
        Assert.NotNull(QrCode.TryEncode(new string('x', QrCode.MaxBytes)));
    }

    [Fact]
    public void Capacity_counts_bytes_not_characters()
    {
        Assert.NotNull(QrCode.TryEncode(new string('é', 106))); // 212 bytes
        Assert.Null(QrCode.TryEncode(new string('é', 107))); // 214 bytes
    }

    [Fact]
    public void The_same_text_always_gives_the_same_modules()
    {
        Assert.Equal(Modules(QrCode.Encode("https://example.com/a")), Modules(QrCode.Encode("https://example.com/a")));
        Assert.NotEqual(Modules(QrCode.Encode("https://example.com/a")), Modules(QrCode.Encode("https://example.com/b")));
    }

    [Fact]
    public void The_function_patterns_are_in_place()
    {
        QrCode code = QrCode.Encode("x");
        int n = code.Size;

        // Finder: a dark 7 x 7 ring, a light ring, a dark 3 x 3 centre, in three corners and not the fourth.
        foreach ((int ox, int oy) in new[] { (0, 0), (n - 7, 0), (0, n - 7) })
        {
            for (int dy = 0; dy < 7; dy++)
            {
                for (int dx = 0; dx < 7; dx++)
                {
                    bool ring = dx is 0 or 6 || dy is 0 or 6;
                    bool centre = dx is >= 2 and <= 4 && dy is >= 2 and <= 4;
                    Assert.Equal(ring || centre, code[ox + dx, oy + dy]);
                }
            }
        }

        // Timing patterns alternate between the finders, starting dark; the module beside the lower-left finder is dark.
        for (int i = 8; i < n - 8; i++)
        {
            Assert.Equal(i % 2 == 0, code[i, 6]);
            Assert.Equal(i % 2 == 0, code[6, i]);
        }

        Assert.True(code[8, n - 8]);
    }

    [Fact]
    public void Format_bits_match_the_standard_for_the_chosen_mask()
    {
        for (int length = 1; length <= 200; length += 37)
        {
            QrCode code = QrCode.Encode(new string('q', length));
            Assert.Equal(FormatM[code.Mask], ReadFormat(code, firstCopy: true));
            Assert.Equal(FormatM[code.Mask], ReadFormat(code, firstCopy: false));
        }
    }

    [Fact]
    public void Version_information_matches_the_standard()
    {
        // Version 7 is 000111110010010100, version 10 is 001010010011010011 (table D.1), written twice.
        foreach ((int version, string expected) in new[] { (7, "000111110010010100"), (10, "001010010011010011") })
        {
            QrCode code = QrCode.Encode(new string('v', QrCode.Capacity(version)));
            Assert.Equal(version, code.Version);
            Assert.Equal(expected, ReadVersion(code, bottomLeft: true));
            Assert.Equal(expected, ReadVersion(code, bottomLeft: false));
        }
    }

    [Fact]
    public void The_svg_is_one_path_with_a_four_module_quiet_zone()
    {
        QrCode code = QrCode.Encode("https://example.com");
        string svg = code.ToSvg();
        int total = code.Size + 8;

        Assert.Contains($"viewBox=\"0 0 {total} {total}\"", svg, StringComparison.Ordinal);
        Assert.Equal(1, Count(svg, "<path"));
        Assert.DoesNotContain("<image", svg, StringComparison.Ordinal);

        // Painting the path's rectangles back gives the modules, and the border of four modules stays light.
        bool[,] painted = Paint(svg, total);
        for (int y = 0; y < total; y++)
        {
            for (int x = 0; x < total; x++)
            {
                bool inside = x >= 4 && x < total - 4 && y >= 4 && y < total - 4;
                Assert.Equal(inside && code[x - 4, y - 4], painted[y, x]);
            }
        }

        Assert.Contains($"viewBox=\"0 0 {code.Size + 2} {code.Size + 2}\"", code.ToSvg(1), StringComparison.Ordinal);
    }

    [Fact]
    public void Modules_outside_the_code_are_refused()
    {
        QrCode code = QrCode.Encode("x");
        Assert.Throws<ArgumentOutOfRangeException>(() => code[code.Size, 0]);
        Assert.Throws<ArgumentOutOfRangeException>(() => code[0, -1]);
        Assert.Throws<ArgumentOutOfRangeException>(() => QrCode.Capacity(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => QrCode.Capacity(11));
    }

    // ---- the decoder ----

    private static int Count(string text, string part) => text.Split(part).Length - 1;

    private static string Modules(QrCode code) => string.Concat(Enumerable.Range(0, code.Size * code.Size).Select(i => code[i % code.Size, i / code.Size] ? '1' : '0'));

    private static bool[,] Paint(string svg, int total)
    {
        bool[,] painted = new bool[total, total];
        string d = svg.Split("d=\"")[1].Split('"')[0];
        foreach (string part in d.Split('M', StringSplitOptions.RemoveEmptyEntries))
        {
            // "x yhNv1h-Nz"
            string[] origin = part.Split('h')[0].Split(' ');
            int x = int.Parse(origin[0], System.Globalization.CultureInfo.InvariantCulture);
            int y = int.Parse(origin[1], System.Globalization.CultureInfo.InvariantCulture);
            int width = int.Parse(part.Split('h')[1].Split('v')[0], System.Globalization.CultureInfo.InvariantCulture);
            for (int i = 0; i < width; i++)
            {
                painted[y, x + i] = true;
            }
        }

        return painted;
    }

    private static string ReadFormat(QrCode code, bool firstCopy)
    {
        int n = code.Size;
        (int X, int Y)[] cells = firstCopy
            ? [(8, 0), (8, 1), (8, 2), (8, 3), (8, 4), (8, 5), (8, 7), (8, 8), (7, 8), (5, 8), (4, 8), (3, 8), (2, 8), (1, 8), (0, 8)]
            : [(n - 1, 8), (n - 2, 8), (n - 3, 8), (n - 4, 8), (n - 5, 8), (n - 6, 8), (n - 7, 8), (n - 8, 8), (8, n - 7), (8, n - 6), (8, n - 5), (8, n - 4), (8, n - 3), (8, n - 2), (8, n - 1)];

        // Bit i of the 15 is cells[i]; the standard writes bit 14 first.
        return string.Concat(cells.Reverse().Select(cell => code[cell.X, cell.Y] ? '1' : '0'));
    }

    private static string ReadVersion(QrCode code, bool bottomLeft)
    {
        int n = code.Size;
        StringBuilder bits = new();
        for (int i = 17; i >= 0; i--)
        {
            int a = n - 11 + (i % 3);
            int b = i / 3;
            bits.Append((bottomLeft ? code[b, a] : code[a, b]) ? '1' : '0');
        }

        return bits.ToString();
    }

    private static bool[] FunctionModules(int version)
    {
        int n = (version * 4) + 17;
        bool[] map = new bool[n * n];
        void Mark(int x0, int y0, int x1, int y1)
        {
            for (int y = Math.Max(0, y0); y <= Math.Min(n - 1, y1); y++)
            {
                for (int x = Math.Max(0, x0); x <= Math.Min(n - 1, x1); x++)
                {
                    map[(y * n) + x] = true;
                }
            }
        }

        Mark(0, 0, 8, 8); // finder, separator and the format bits beside it
        Mark(n - 8, 0, n - 1, 8);
        Mark(0, n - 8, 8, n - 1);
        Mark(6, 0, 6, n - 1); // timing
        Mark(0, 6, n - 1, 6);
        if (version >= 7)
        {
            Mark(n - 11, 0, n - 9, 5);
            Mark(0, n - 11, 5, n - 9);
        }

        int[][] centres = [[], [6, 18], [6, 22], [6, 26], [6, 30], [6, 34], [6, 22, 38], [6, 24, 42], [6, 26, 46], [6, 28, 50]];
        int[] list = centres[version - 1];
        foreach (int cy in list)
        {
            foreach (int cx in list)
            {
                bool onFinder = (cx == 6 && cy == 6) || (cx == 6 && cy == list[^1]) || (cx == list[^1] && cy == 6);
                if (!onFinder)
                {
                    Mark(cx - 2, cy - 2, cx + 2, cy + 2);
                }
            }
        }

        return map;
    }

    private static string Decode(QrCode code)
    {
        int n = code.Size;
        bool[] function = FunctionModules(code.Version);
        int mask = Array.IndexOf(FormatM, ReadFormat(code, firstCopy: true));
        Assert.Equal(code.Mask, mask);

        // Walk the modules in the order of the standard: two-column strips from the right, alternately up and down.
        List<bool> bits = [];
        bool upward = true;
        for (int right = n - 1; right >= 1; right -= 2)
        {
            int column = right == 6 ? 5 : right;
            if (right == 6)
            {
                right = 5;
            }

            for (int step = 0; step < n; step++)
            {
                int y = upward ? n - 1 - step : step;
                for (int x = column; x >= column - 1; x--)
                {
                    if (!function[(y * n) + x])
                    {
                        bool bit = code[x, y] ^ MaskBit(mask, x, y);
                        bits.Add(bit);
                    }
                }
            }

            upward = !upward;
        }

        (int dataTotal, int ecc, int blocks) = Table[code.Version - 1];
        int total = dataTotal + (ecc * blocks);
        byte[] words = new byte[total];
        for (int i = 0; i < total; i++)
        {
            for (int b = 0; b < 8; b++)
            {
                words[i] = (byte)((words[i] << 1) | (bits[(i * 8) + b] ? 1 : 0));
            }
        }

        // De-interleave: the first blocks are shorter by one data codeword when the total does not divide.
        int shortBlocks = blocks - (total % blocks);
        int[] dataLengths = [.. Enumerable.Range(0, blocks).Select(i => (total / blocks) - ecc + (i < shortBlocks ? 0 : 1))];
        List<byte>[] block = [.. Enumerable.Range(0, blocks).Select(_ => new List<byte>())];
        int at = 0;
        for (int column = 0; column < dataLengths.Max(); column++)
        {
            for (int i = 0; i < blocks; i++)
            {
                if (column < dataLengths[i])
                {
                    block[i].Add(words[at++]);
                }
            }
        }

        for (int column = 0; column < ecc; column++)
        {
            for (int i = 0; i < blocks; i++)
            {
                block[i].Add(words[at++]);
            }
        }

        // Every block, data then error correction, is a multiple of the generator: its value at alpha^0 .. alpha^(ecc-1) is zero.
        foreach (List<byte> codeword in block)
        {
            int root = 1;
            for (int i = 0; i < ecc; i++)
            {
                int value = 0;
                foreach (byte coefficient in codeword)
                {
                    value = GfMultiply(value, root) ^ coefficient;
                }

                Assert.Equal(0, value);
                root = GfMultiply(root, 2);
            }
        }

        List<byte> data = [];
        for (int i = 0; i < blocks; i++)
        {
            data.AddRange(block[i].Take(dataLengths[i]));
        }

        // Byte mode: 0100, the length in 8 bits (16 from version 10), the bytes.
        int position = 0;
        int Read(int count)
        {
            int value = 0;
            for (int i = 0; i < count; i++, position++)
            {
                value = (value << 1) | ((data[position / 8] >> (7 - (position % 8))) & 1);
            }

            return value;
        }

        Assert.Equal(0b0100, Read(4));
        int length = Read(code.Version < 10 ? 8 : 16);
        byte[] payload = [.. Enumerable.Range(0, length).Select(_ => (byte)Read(8))];
        return Encoding.UTF8.GetString(payload);
    }

    private static bool MaskBit(int mask, int x, int y) => mask switch
    {
        0 => (x + y) % 2 == 0,
        1 => y % 2 == 0,
        2 => x % 3 == 0,
        3 => (x + y) % 3 == 0,
        4 => ((y / 2) + (x / 3)) % 2 == 0,
        5 => ((x * y) % 2) + ((x * y) % 3) == 0,
        6 => (((x * y) % 2) + ((x * y) % 3)) % 2 == 0,
        _ => (((x + y) % 2) + ((x * y) % 3)) % 2 == 0,
    };

    private static int GfMultiply(int a, int b)
    {
        int result = 0;
        while (b > 0)
        {
            if ((b & 1) != 0)
            {
                result ^= a;
            }

            a <<= 1;
            if ((a & 0x100) != 0)
            {
                a ^= 0x11D;
            }

            b >>= 1;
        }

        return result;
    }
}
