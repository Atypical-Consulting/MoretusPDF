using System.Globalization;
using System.Text;
using UglyToad.PdfPig.Tokens;
using static MoretusPDF.Pdf.PdfFormat;

namespace MoretusPDF.Pdf;

/// <summary>
/// Writes PdfPig tokens back as PDF syntax. <see cref="Write"/> keeps indirect references as they
/// are, for an incremental update (<see cref="PdfUpdate"/>) that rewrites an object of the same file;
/// <see cref="TryWriteScalar"/> is shared with <see cref="PdfImporter"/>, which renumbers references.
/// Strings are written as hexadecimal strings of their bytes, numbers through <see cref="Num"/>.
/// </summary>
internal static class PdfTokens
{
    private const int MaxDepth = 256;

    /// <summary>The PDF syntax of a token, with its references unchanged.</summary>
    public static string Serialize(IToken token)
    {
        StringBuilder output = new();
        Write(token, output);
        return output.ToString();
    }

    /// <summary>Appends the PDF syntax of a token, with its references unchanged; a stream or an unknown token is written as <c>null</c>.</summary>
    public static void Write(IToken token, StringBuilder output) => WriteAt(token, output, 0);

    /// <summary>
    /// The PDF syntax of a dictionary with some entries changed: <paramref name="changes"/> replaces
    /// the value of a key in place (a null value removes the key) and appends the keys the dictionary
    /// does not have, in the order given.
    /// </summary>
    public static string WithChanges(DictionaryToken dictionary, IEnumerable<KeyValuePair<string, string?>> changes)
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        ArgumentNullException.ThrowIfNull(changes);
        List<KeyValuePair<string, string?>> ordered = [.. changes];
        Dictionary<string, string?> byKey = new(StringComparer.Ordinal);
        foreach ((string key, string? value) in ordered)
        {
            byKey[key] = value;
        }

        StringBuilder output = new("<<");
        foreach ((string key, IToken value) in dictionary.Data)
        {
            if (byKey.TryGetValue(key, out string? changed))
            {
                if (changed is not null)
                {
                    output.Append(' ').Append(Name(key)).Append(' ').Append(changed);
                }

                continue;
            }

            output.Append(' ').Append(Name(key)).Append(' ');
            WriteAt(value, output, 1);
        }

        HashSet<string> appended = new(StringComparer.Ordinal);
        foreach ((string key, _) in ordered)
        {
            if (!dictionary.Data.ContainsKey(key) && appended.Add(key) && byKey[key] is string added)
            {
                output.Append(' ').Append(Name(key)).Append(' ').Append(added);
            }
        }

        return output.Append(" >>").ToString();
    }

    /// <summary>Appends a name, number, boolean, string or hexadecimal string; false for any other token.</summary>
    public static bool TryWriteScalar(IToken token, StringBuilder output)
    {
        ArgumentNullException.ThrowIfNull(output);
        switch (token)
        {
            case NameToken name:
                output.Append(Name(name.Data));
                return true;
            case NumericToken number:
                output.Append(number.HasDecimalPlaces ? Num(number.Double) : number.Long.ToString(CultureInfo.InvariantCulture));
                return true;
            case BooleanToken boolean:
                output.Append(boolean.Data ? "true" : "false");
                return true;
            case StringToken text:
                output.Append('<').Append(Convert.ToHexString(text.GetBytes())).Append('>');
                return true;
            case HexToken hex:
                output.Append('<').Append(Convert.ToHexString(hex.Bytes)).Append('>');
                return true;
            default:
                return false;
        }
    }

    private static void WriteAt(IToken token, StringBuilder output, int depth)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (depth > MaxDepth)
        {
            throw new InvalidDataException("The object is nested too deeply.");
        }

        switch (token)
        {
            case IndirectReferenceToken reference:
                output.Append(CultureInfo.InvariantCulture, $"{reference.Data.ObjectNumber} {reference.Data.Generation} R");
                break;
            case ArrayToken array:
                output.Append('[');
                foreach (IToken item in array.Data)
                {
                    WriteAt(item, output, depth + 1);
                    output.Append(' ');
                }

                output.Append(']');
                break;
            case DictionaryToken dictionary:
                output.Append("<<");
                foreach ((string key, IToken value) in dictionary.Data)
                {
                    output.Append(' ').Append(Name(key)).Append(' ');
                    WriteAt(value, output, depth + 1);
                }

                output.Append(" >>");
                break;
            default:
                if (!TryWriteScalar(token, output))
                {
                    output.Append("null");
                }

                break;
        }
    }
}
