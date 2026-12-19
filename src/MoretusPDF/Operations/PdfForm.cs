using MoretusPDF.Drawing;
using MoretusPDF.Pdf;

namespace MoretusPDF.Operations;

/// <summary>
/// Reads and fills the AcroForm fields of an existing PDF. Filling appends an incremental update:
/// the original bytes stay an exact prefix of the output, so usage rights, signatures, metadata and
/// structure are kept, and every changed field gets a new appearance drawn by the library (no viewer
/// needs <c>NeedAppearances</c>).
/// </summary>
public static class PdfForm
{
    /// <summary>
    /// The terminal fields of a PDF's form, in the order of its field tree; empty when it has no form.
    /// </summary>
    /// <param name="pdf">The PDF file.</param>
    /// <exception cref="ArgumentNullException"><paramref name="pdf"/> is null.</exception>
    /// <exception cref="NotSupportedException">The file is encrypted.</exception>
    /// <exception cref="InvalidDataException">PdfPig cannot open the file in strict mode (repair it first, for example through <see cref="PdfMerger.Merge(byte[], IEnumerable{MergeGroup})"/>).</exception>
    public static IReadOnlyList<FormField> GetFields(byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        using PdfUpdate update = new(pdf);
        AcroFormReader form = new(update.Document);
        return [.. form.Fields.Select(field => field.Describe())];
    }

    /// <summary>
    /// Fills fields of a PDF form and returns the original file followed by an incremental update.
    /// Each value is keyed by the field's fully qualified name (<see cref="FormField.Name"/>): a text
    /// field takes any text (a line break only when it is multi-line, at most its
    /// <see cref="FormField.MaxLength"/> characters), a check box or radio group takes one of its
    /// <see cref="FormField.Options"/> or <c>Off</c>, and a choice field takes one of its options, or
    /// any text for an editable combo box. A field set to <c>0 Tf</c> (auto size) is drawn at the
    /// largest size up to 12 pt that fits, and never below 4 pt. A password field shows one asterisk per character of its value, which is not stored; a widget turned by <c>/MK /R</c> is drawn turned; and a text or choice field that has a value but no appearance (a form that relied on <c>NeedAppearances</c>) gets one. The update removes
    /// <c>NeedAppearances</c> and <c>/XFA</c> from the form; fields not named keep their objects.
    /// Filling the same input twice gives the same bytes.
    /// </summary>
    /// <param name="pdf">The PDF file.</param>
    /// <param name="values">The new values, by fully qualified field name. With no value, the file is returned unchanged unless the form is flattened.</param>
    /// <param name="options">The font to draw the appearances with and whether to flatten the form; null for the defaults.</param>
    /// <exception cref="ArgumentNullException"><paramref name="pdf"/> or <paramref name="values"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// A name is not a field of the form (the message lists every unknown name); a field is read-only,
    /// a push button or a signature field; a value is not valid for its field; or
    /// <see cref="FormFillOptions.FontFamily"/> is not a registered family.
    /// </exception>
    /// <exception cref="NotSupportedException">
    /// The file is encrypted; it is certified with no changes allowed (<c>/Perms /DocMDP</c> with
    /// <c>P</c> 1); without <see cref="FormFillOptions.FontFamily"/>, a field's <c>/DA</c> font is not
    /// a simple font with a WinAnsi, Standard or MacRoman encoding, or cannot encode a character of its
    /// value (the message names the field and the character); the file claims PDF/A and an
    /// appearance would need a font that is not embedded; a value has a character no font of <see cref="FormFillOptions.FontFamily"/> has; or <see cref="FormFillOptions.Flatten"/> is
    /// set and a signature field is signed.
    /// </exception>
    /// <exception cref="InvalidDataException">PdfPig cannot open the file in strict mode (repair it first, for example through <see cref="PdfMerger.Merge(byte[], IEnumerable{MergeGroup})"/>).</exception>
    public static byte[] Fill(byte[] pdf, IReadOnlyDictionary<string, string> values, FormFillOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        ArgumentNullException.ThrowIfNull(values);
        if (options?.FontFamily is string family && !FontManager.IsRegistered(family))
        {
            throw new ArgumentException($"The font family '{family}' is not registered. Register it with FontManager.RegisterFont first.", nameof(options));
        }

        using PdfUpdate update = new(pdf);
        FormFiller filler = new(update, options ?? new FormFillOptions());
        return filler.Fill(values) ?? pdf.ToArray();
    }
}
