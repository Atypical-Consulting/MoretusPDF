using System.Globalization;
using System.Text;

namespace MoretusPDF.Pdf;

internal static class PdfFormat
{
    /// <summary>Invariant number with at most 4 decimals, no exponent.</summary>
    public static string Num(double value)
    {
        double rounded = Math.Round(value, 4);
        if (!(Math.Abs(rounded) < 1e9))
        {
            string text = rounded.ToString("0.####", CultureInfo.InvariantCulture);
            return text == "-0" ? "0" : text;
        }

        // Content streams write several numbers per operator: format them as ten-thousandths, which
        // gives exactly the "0.####" text below 1e9 without the cost of a custom numeric format.
        long units = (long)Math.Round(rounded * 10_000);
        if (units == 0)
        {
            return "0";
        }

        long magnitude = Math.Abs(units);
        Span<char> buffer = stackalloc char[32];
        int length = 0;
        if (units < 0)
        {
            buffer[length++] = '-';
        }

        (magnitude / 10_000).TryFormat(buffer[length..], out int written, default, CultureInfo.InvariantCulture);
        length += written;
        int fraction = (int)(magnitude % 10_000);
        if (fraction != 0)
        {
            buffer[length++] = '.';
            fraction.TryFormat(buffer[length..], out written, "D4", CultureInfo.InvariantCulture);
            length += written;
            while (buffer[length - 1] == '0')
            {
                length--;
            }
        }

        return new string(buffer[..length]);
    }

    /// <summary>A text string for the document information dictionary (UTF-16BE with BOM when not ASCII).</summary>
    public static string TextString(string value)
    {
        bool ascii = value.All(c => c is >= ' ' and < (char)0x7F);
        if (ascii)
        {
            return "(" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("(", "\\(", StringComparison.Ordinal).Replace(")", "\\)", StringComparison.Ordinal) + ")";
        }

        return "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(value)) + ">";
    }

    /// <summary>
    /// A 7-bit ASCII literal string, as /URI requires: bytes outside printable ASCII (UTF-8 of
    /// non-ASCII characters, spaces, controls) are percent-encoded; parentheses and backslashes escaped.
    /// </summary>
    public static string AsciiString(string value)
    {
        StringBuilder builder = new("(");
        foreach (byte b in Encoding.UTF8.GetBytes(value))
        {
            if (b is <= 0x20 or >= 0x7F)
            {
                builder.Append(CultureInfo.InvariantCulture, $"%{b:X2}");
            }
            else
            {
                if (b is (byte)'(' or (byte)')' or (byte)'\\')
                {
                    builder.Append('\\');
                }

                builder.Append((char)b);
            }
        }

        return builder.Append(')').ToString();
    }

    public static string Date(DateTimeOffset value)
    {
        TimeSpan offset = value.Offset;
        string sign = offset < TimeSpan.Zero ? "-" : "+";
        TimeSpan abs = offset.Duration();
        return string.Create(CultureInfo.InvariantCulture, $"(D:{value:yyyyMMddHHmmss}{sign}{abs.Hours:D2}'{abs.Minutes:D2}')");
    }

    public static string Name(string value)
    {
        StringBuilder builder = new("/");
        foreach (byte b in Encoding.UTF8.GetBytes(value))
        {
            bool regular = b is > 0x20 and < 0x7F && "()<>[]{}/%#".IndexOf((char)b, StringComparison.Ordinal) < 0;
            builder.Append(regular ? ((char)b).ToString() : string.Create(CultureInfo.InvariantCulture, $"#{b:X2}"));
        }

        return builder.ToString();
    }
}
