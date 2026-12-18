using System.Text;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>
/// Text with <c>{column}</c> fields, filled from one row of a table. <c>{{</c> and <c>}}</c> stand for a literal brace;
/// a lone brace that does not form a field (no closing brace, or nothing between the braces) is kept as text. A column
/// is found by its name, ignoring case and surrounding spaces. A column that is empty in a row gives empty text.
/// Pure: the same template and row always give the same text.
/// </summary>
public sealed class MailTemplate
{
    private readonly List<(string Text, bool IsField)> _parts;

    private MailTemplate(List<(string Text, bool IsField)> parts)
    {
        _parts = parts;
        Fields = [.. parts.Where(part => part.IsField).Select(part => part.Text).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The columns the template uses, each once, in the order of first use (the name as first written, trimmed).</summary>
    public IReadOnlyList<string> Fields { get; }

    /// <summary>Reads <paramref name="text"/> (null counts as empty).</summary>
    public static MailTemplate Parse(string? text)
    {
        string source = text ?? string.Empty;
        List<(string Text, bool IsField)> parts = [];
        StringBuilder literal = new();

        void Flush()
        {
            if (literal.Length > 0)
            {
                parts.Add((literal.ToString(), false));
                literal.Clear();
            }
        }

        for (int i = 0; i < source.Length; i++)
        {
            char c = source[i];
            if (c == '{' && i + 1 < source.Length && source[i + 1] == '{')
            {
                literal.Append('{');
                i++;
            }
            else if (c == '}' && i + 1 < source.Length && source[i + 1] == '}')
            {
                literal.Append('}');
                i++;
            }
            else if (c == '{')
            {
                int close = source.IndexOfAny(['}', '{', '\n'], i + 1);
                string name = close > 0 && source[close] == '}' ? source[(i + 1)..close].Trim() : string.Empty;
                if (name.Length == 0)
                {
                    literal.Append(c);
                }
                else
                {
                    Flush();
                    parts.Add((name, true));
                    i = close;
                }
            }
            else
            {
                literal.Append(c);
            }
        }

        Flush();
        return new MailTemplate(parts);
    }

    /// <summary>The index of the column called <paramref name="name"/> among <paramref name="headers"/>, or -1.</summary>
    public static int FindColumn(IReadOnlyList<string> headers, string name)
    {
        ArgumentNullException.ThrowIfNull(headers);
        string wanted = (name ?? string.Empty).Trim();
        for (int i = 0; i < headers.Count; i++)
        {
            if (string.Equals(headers[i].Trim(), wanted, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>The fields that name no column of <paramref name="headers"/>.</summary>
    public IReadOnlyList<string> MissingColumns(IReadOnlyList<string> headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        return [.. Fields.Where(field => FindColumn(headers, field) < 0)];
    }

    /// <summary>The text with every field replaced by the row's cell. A field with no column is left as <c>{name}</c>.</summary>
    public string Expand(IReadOnlyList<string> headers, IReadOnlyList<string> row)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(row);
        StringBuilder result = new();
        foreach ((string text, bool isField) in _parts)
        {
            if (!isField)
            {
                result.Append(text);
                continue;
            }

            int column = FindColumn(headers, text);
            if (column < 0)
            {
                result.Append('{').Append(text).Append('}');
            }
            else if (column < row.Count)
            {
                result.Append(row[column]);
            }
        }

        return result.ToString();
    }
}
