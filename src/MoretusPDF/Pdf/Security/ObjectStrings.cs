using System.Text;
using System.Text.RegularExpressions;

namespace MoretusPDF.Pdf.Security;

/// <summary>
/// Finds the string tokens of a serialized PDF object (a non-stream body or a stream dictionary) and writes each one
/// back as a hex string of transformed bytes. Literal strings are decoded first (ISO 32000-2 §7.3.4.2: nesting, the
/// escapes, octal codes, line continuations, an unescaped end of line read as a line feed), hex strings too (§7.3.4.3:
/// white space skipped, an odd final digit followed by 0). Names and comments are copied unchanged, and
/// <c>&lt;&lt;</c> opens a dictionary, not a string.
/// </summary>
internal static partial class ObjectStrings
{
    /// <summary>Rewrites every string of <paramref name="body"/> as <c>&lt;HEX(transform(bytes))&gt;</c>, in order.</summary>
    /// <exception cref="InvalidDataException">A string is not terminated, or a hex string holds a non-hex character.</exception>
    public static byte[] Rewrite(ReadOnlySpan<byte> body, Func<byte[], byte[]> transform)
    {
        using MemoryStream output = new(body.Length + 64);
        int i = 0;
        while (i < body.Length)
        {
            switch (body[i])
            {
                case (byte)'(':
                    WriteHex(output, transform(Literal(body, ref i)));
                    break;
                case (byte)'<' when i + 1 < body.Length && body[i + 1] == '<':
                    output.Write("<<"u8);
                    i += 2;
                    break;
                case (byte)'<':
                    WriteHex(output, transform(Hex(body, ref i)));
                    break;
                case (byte)'/':
                    i = Copy(body, i, output, static b => !IsWhitespace(b) && !IsDelimiter(b));
                    break;
                case (byte)'%':
                    i = Copy(body, i, output, static b => b is not ((byte)'\r' or (byte)'\n'));
                    break;
                default:
                    output.WriteByte(body[i++]);
                    break;
            }
        }

        return output.ToArray();
    }

    /// <summary>Whether a stream dictionary has <c>/Type /Metadata</c>: its data stays in clear when metadata is not encrypted.</summary>
    public static bool IsMetadata(ReadOnlySpan<byte> dictionary) => MetadataType().IsMatch(Encoding.Latin1.GetString(dictionary));

    /// <summary>Copies the token starting at <paramref name="start"/>: its first byte, then every byte that <paramref name="keep"/> accepts.</summary>
    private static int Copy(ReadOnlySpan<byte> body, int start, MemoryStream output, Func<byte, bool> keep)
    {
        int end = start + 1;
        while (end < body.Length && keep(body[end]))
        {
            end++;
        }

        output.Write(body[start..end]);
        return end;
    }

    /// <summary>Decodes the literal string opening at <paramref name="i"/> and leaves <paramref name="i"/> after its closing parenthesis.</summary>
    private static byte[] Literal(ReadOnlySpan<byte> body, ref int i)
    {
        List<byte> bytes = [];
        int depth = 1;
        i++;
        while (true)
        {
            byte c = i < body.Length ? body[i++] : throw Unterminated("literal");
            switch (c)
            {
                case (byte)'\\':
                    byte escaped = i < body.Length ? body[i++] : throw Unterminated("literal");
                    Escape(body, escaped, ref i, bytes);
                    break;
                case (byte)'(':
                    depth++;
                    bytes.Add(c);
                    break;
                case (byte)')':
                    if (--depth == 0)
                    {
                        return [.. bytes];
                    }

                    bytes.Add(c);
                    break;
                case (byte)'\r':
                    // An unescaped end of line (CR, LF or CR LF) is read as a single line feed.
                    bytes.Add((byte)'\n');
                    if (i < body.Length && body[i] == '\n')
                    {
                        i++;
                    }

                    break;
                default:
                    bytes.Add(c);
                    break;
            }
        }
    }

    /// <summary>Decodes the escape whose character after the backslash is <paramref name="escaped"/>.</summary>
    private static void Escape(ReadOnlySpan<byte> body, byte escaped, ref int i, List<byte> bytes)
    {
        switch (escaped)
        {
            case (byte)'n':
                bytes.Add((byte)'\n');
                break;
            case (byte)'r':
                bytes.Add((byte)'\r');
                break;
            case (byte)'t':
                bytes.Add((byte)'\t');
                break;
            case (byte)'b':
                bytes.Add((byte)'\b');
                break;
            case (byte)'f':
                bytes.Add((byte)'\f');
                break;
            case (byte)'\r':
                // Line continuation: the backslash and the end of line are not part of the string.
                if (i < body.Length && body[i] == '\n')
                {
                    i++;
                }

                break;
            case (byte)'\n':
                break;
            case >= (byte)'0' and <= (byte)'7':
                // One to three octal digits; a value over 255 keeps its low-order byte.
                int value = escaped - '0';
                for (int digits = 1; digits < 3 && i < body.Length && body[i] is >= (byte)'0' and <= (byte)'7'; digits++)
                {
                    value = (value * 8) + (body[i++] - '0');
                }

                bytes.Add((byte)(value & 0xFF));
                break;
            default:
                // \( \) \\ and any unknown escape: the character itself.
                bytes.Add(escaped);
                break;
        }
    }

    /// <summary>Decodes the hex string opening at <paramref name="i"/> and leaves <paramref name="i"/> after its closing bracket.</summary>
    private static byte[] Hex(ReadOnlySpan<byte> body, ref int i)
    {
        List<byte> bytes = [];
        int high = -1;
        i++;
        while (true)
        {
            byte c = i < body.Length ? body[i++] : throw Unterminated("hex");
            if (c == '>')
            {
                if (high >= 0)
                {
                    bytes.Add((byte)(high << 4));
                }

                return [.. bytes];
            }

            if (IsWhitespace(c))
            {
                continue;
            }

            int nibble = c switch
            {
                >= (byte)'0' and <= (byte)'9' => c - '0',
                >= (byte)'A' and <= (byte)'F' => c - 'A' + 10,
                >= (byte)'a' and <= (byte)'f' => c - 'a' + 10,
                _ => throw new InvalidDataException($"A hex string holds the non-hex character 0x{c:X2}."),
            };
            if (high < 0)
            {
                high = nibble;
            }
            else
            {
                bytes.Add((byte)((high << 4) | nibble));
                high = -1;
            }
        }
    }

    private static void WriteHex(MemoryStream output, byte[] bytes)
    {
        output.WriteByte((byte)'<');
        output.Write(Encoding.ASCII.GetBytes(Convert.ToHexString(bytes)));
        output.WriteByte((byte)'>');
    }

    private static InvalidDataException Unterminated(string kind) => new($"A {kind} string is not terminated.");

    private static bool IsWhitespace(byte b) => b is 0 or (byte)'\t' or (byte)'\n' or (byte)'\f' or (byte)'\r' or (byte)' ';

    private static bool IsDelimiter(byte b) => b is (byte)'(' or (byte)')' or (byte)'<' or (byte)'>' or (byte)'[' or (byte)']' or (byte)'{' or (byte)'}' or (byte)'/' or (byte)'%';

    [GeneratedRegex(@"/Type\s*/Metadata(?![^\s()<>\[\]{}/%])")]
    private static partial Regex MetadataType();
}
