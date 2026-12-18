using MoretusPDF.Demo.Documents.Fonts;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>The data the labels are filled from: one name per column, then the rows.</summary>
/// <param name="Headers">The column names, which the <c>{column}</c> fields refer to.</param>
/// <param name="Rows">One label per row, each as wide as <paramref name="Headers"/>.</param>
public sealed record LabelData(IReadOnlyList<string> Headers, IReadOnlyList<IReadOnlyList<string>> Rows)
{
    /// <summary>The most labels one run makes: the PDF is built on one browser thread.</summary>
    public const int MaxLabels = 1000;

    /// <summary>The rows of a parsed CSV table.</summary>
    public static LabelData FromCsv(CsvTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        return new LabelData(table.Headers, table.Rows);
    }

    /// <summary>The text of a list with one label per line, as one column called "Text".</summary>
    public static LabelData FromLines(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string[] lines = [.. text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).Select(line => line.Trim()).Where(line => line.Length > 0)];
        return new LabelData(["Text"], [.. lines.Select(line => (IReadOnlyList<string>)[line])]);
    }
}

/// <summary>How the labels look and where they start.</summary>
public sealed class LabelOptions
{
    /// <summary>The grid of the sheet.</summary>
    public LabelTemplate Template { get; set; } = LabelTemplates.All[0];

    /// <summary>The text of a label: <c>{column}</c> is replaced by that column's value, a line break starts a new line.</summary>
    public string TextTemplate { get; set; } = string.Empty;

    /// <summary>The text of the QR code of a label, filled the same way; empty for no QR code.</summary>
    public string QrTemplate { get; set; } = string.Empty;

    /// <summary>The slot of the first sheet where the first label goes, from 1: the slots before it stay empty (a part-used sheet).</summary>
    public int StartPosition { get; set; } = 1;

    /// <summary>Draws a thin outline around every slot, to check the grid on plain paper.</summary>
    public bool ShowOutlines { get; set; }

    /// <summary>The font size of the text, in points.</summary>
    public float FontSize { get; set; } = 10;

    /// <summary>The font family.</summary>
    public string FontFamily { get; set; } = DemoFonts.Roboto;
}

/// <summary>The PDF, and what could not be done exactly as asked.</summary>
/// <param name="Pdf">The PDF bytes: one A4 page per sheet.</param>
/// <param name="LabelCount">The labels placed.</param>
/// <param name="SheetCount">The sheets (pages).</param>
/// <param name="MissingFields">The <c>{fields}</c> that name no column; they are left as typed on the labels.</param>
/// <param name="QrProblems">One message per label whose QR code could not be made; that label has none.</param>
/// <param name="Truncated">True when there were more than <see cref="LabelData.MaxLabels"/> rows and the rest were left out.</param>
public sealed record LabelOutcome(byte[] Pdf, int LabelCount, int SheetCount, IReadOnlyList<string> MissingFields, IReadOnlyList<string> QrProblems, bool Truncated);
