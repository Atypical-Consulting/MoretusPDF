using System.Globalization;
using System.Text;
using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Operations;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>Why the form filler cannot work on a file.</summary>
public enum FormProblem
{
    /// <summary>The file has fields to fill.</summary>
    None,

    /// <summary>The file is a PDF without form fields.</summary>
    NoFields,

    /// <summary>The file is encrypted: <see cref="PdfForm"/> does not fill encrypted files.</summary>
    Encrypted,

    /// <summary>The file cannot be read in strict mode (the message says why).</summary>
    Unreadable,
}

/// <summary>The fields of a PDF, or why there are none to fill.</summary>
/// <param name="Fields">The terminal fields, in the order of the form's field tree.</param>
/// <param name="Problem">Why the file cannot be filled, or <see cref="FormProblem.None"/>.</param>
/// <param name="Message">The library's message for <see cref="FormProblem.Unreadable"/>, else null.</param>
public sealed record FormRead(IReadOnlyList<FormField> Fields, FormProblem Problem, string? Message = null);

/// <summary>
/// Reads and fills the AcroForm fields of a PDF through <see cref="PdfForm"/>, in the browser. The appearances are
/// drawn with the demo's body font, so any character a visitor types renders, and the result is the original file
/// followed by an incremental update (or, flattened, with the values drawn into the pages).
/// </summary>
public static class FormFiller
{
    /// <summary>The fields of <paramref name="pdf"/>, or the reason it has none to fill.</summary>
    public static FormRead Read(byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        try
        {
            IReadOnlyList<FormField> fields = PdfForm.GetFields(pdf);
            return fields.Count == 0 ? new FormRead([], FormProblem.NoFields) : new FormRead(fields, FormProblem.None);
        }
        catch (NotSupportedException)
        {
            return new FormRead([], FormProblem.Encrypted);
        }
        catch (InvalidDataException exception)
        {
            return new FormRead([], FormProblem.Unreadable, exception.Message);
        }
    }

    /// <summary>Whether a visitor can change <paramref name="field"/>: not read-only, and not a push button or a signature.</summary>
    public static bool IsFillable(FormField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        return !field.IsReadOnly && field.Type is not (FormFieldType.PushButton or FormFieldType.Signature);
    }

    /// <summary>
    /// The values to pass to <see cref="PdfForm.Fill"/>: those of <paramref name="values"/> that differ from the
    /// fields' current values, for the fillable fields only, by name.
    /// </summary>
    public static Dictionary<string, string> Changes(IReadOnlyList<FormField> fields, IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(fields);
        ArgumentNullException.ThrowIfNull(values);
        Dictionary<string, string> changes = new(StringComparer.Ordinal);
        foreach (FormField field in fields.Where(IsFillable))
        {
            if (values.TryGetValue(field.Name, out string? value) && !string.Equals(value, field.Value ?? Empty(field), StringComparison.Ordinal))
            {
                changes[field.Name] = value;
            }
        }

        return changes;
    }

    /// <summary>The value a field holds when it has none: <c>Off</c> for a button, empty text otherwise.</summary>
    public static string Empty(FormField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        return field.Type is FormFieldType.CheckBox or FormFieldType.RadioGroup ? "Off" : string.Empty;
    }

    /// <summary>
    /// Fills <paramref name="pdf"/> with <paramref name="values"/> (by fully qualified name), drawing with the demo's
    /// body font, and flattens it when <paramref name="flatten"/> is set.
    /// </summary>
    /// <exception cref="ArgumentException">A name is unknown, a field cannot be filled or a value is not valid for its field.</exception>
    /// <exception cref="NotSupportedException">The file is encrypted, certified with no changes allowed, or has a signed signature field to flatten.</exception>
    /// <exception cref="InvalidDataException">The file cannot be read in strict mode.</exception>
    public static byte[] Fill(byte[] pdf, IReadOnlyDictionary<string, string> values, bool flatten)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        ArgumentNullException.ThrowIfNull(values);
        return PdfForm.Fill(pdf, values, new FormFillOptions { FontFamily = DemoFonts.Roboto, Flatten = flatten });
    }

    /// <summary>The C# that fills a form like <see cref="Fill"/> with <paramref name="values"/>.</summary>
    public static string Code(IReadOnlyDictionary<string, string> values, bool flatten)
    {
        ArgumentNullException.ThrowIfNull(values);
        StringBuilder code = new();
        code.AppendLine("using MoretusPDF.Drawing;");
        code.AppendLine("using MoretusPDF.Operations;");
        code.AppendLine();
        code.AppendLine("// A registered family draws every character a value holds, and is embedded in the update.");
        code.AppendLine("FontManager.RegisterFont(File.OpenRead(\"Roboto-Regular.ttf\"));");
        code.AppendLine("byte[] pdf = File.ReadAllBytes(\"form.pdf\");");
        code.AppendLine();
        code.AppendLine("// Read the fields: name, type, value, options, flags and page.");
        code.AppendLine("foreach (FormField field in PdfForm.GetFields(pdf))");
        code.AppendLine("{");
        code.AppendLine("    Console.WriteLine($\"{field.Name} ({field.Type}) = {field.Value}\");");
        code.AppendLine("}");
        code.AppendLine();
        code.AppendLine("byte[] filled = PdfForm.Fill(pdf, new Dictionary<string, string>");
        code.AppendLine("{");
        foreach ((string name, string value) in values.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            code.Append(CultureInfo.InvariantCulture, $"    [{Literal(name)}] = {Literal(value)},").AppendLine();
        }

        code.AppendLine("},");
        code.Append(CultureInfo.InvariantCulture, $"new FormFillOptions {{ FontFamily = \"{DemoFonts.Roboto}\", Flatten = {(flatten ? "true" : "false")} }});").AppendLine();
        code.AppendLine("File.WriteAllBytes(\"form-filled.pdf\", filled);");
        return code.ToString();
    }

    /// <summary>A C# string literal for <paramref name="text"/>.</summary>
    private static string Literal(string text)
    {
        StringBuilder literal = new("\"");
        foreach (char c in text)
        {
            literal.Append(c switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                _ when char.IsControl(c) => string.Create(CultureInfo.InvariantCulture, $"\\u{(int)c:x4}"),
                _ => c.ToString(),
            });
        }

        return literal.Append('"').ToString();
    }
}
