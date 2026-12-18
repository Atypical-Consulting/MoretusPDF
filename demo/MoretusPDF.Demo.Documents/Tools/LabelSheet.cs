using System.Globalization;
using System.Text.RegularExpressions;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>
/// Lays labels out on A4 sheets: one page per sheet, every label at the exact position of its template slot, the text
/// filled from the data and an optional QR code drawn as one vector path. Pure: the same data and options give the same
/// bytes. Whatever the data, <see cref="Create"/> returns a PDF; what could not be done is in the outcome.
/// </summary>
public static partial class LabelSheet
{
    private const float PaddingMillimetres = 2;

    /// <summary>
    /// Makes the sheets. The first label goes to slot <see cref="LabelOptions.StartPosition"/> of the first sheet.
    /// </summary>
    /// <exception cref="ArgumentException">The template cannot be printed on A4 (see <see cref="LabelTemplate.Problem"/>).</exception>
    public static LabelOutcome Create(LabelData data, LabelOptions options)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(options);
        LabelTemplate template = options.Template;
        string? problem = template.Problem();
        if (problem is not null)
        {
            throw new ArgumentException(problem, nameof(options));
        }

        bool truncated = data.Rows.Count > LabelData.MaxLabels;
        IReadOnlyList<IReadOnlyList<string>> rows = truncated ? [.. data.Rows.Take(LabelData.MaxLabels)] : data.Rows;
        int perSheet = template.PerSheet;
        int offset = Math.Clamp(options.StartPosition, 1, perSheet) - 1;
        int sheets = Math.Max(1, (offset + rows.Count + perSheet - 1) / perSheet);

        Dictionary<string, int> columns = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < data.Headers.Count; i++)
        {
            columns.TryAdd(data.Headers[i].Trim(), i);
        }

        List<string> missing = [];
        List<string> qrProblems = [];
        Dictionary<string, (SvgImage? Image, string? Problem)> qrCache = [];
        Filled?[] labels = new Filled?[offset + rows.Count];
        for (int i = 0; i < rows.Count; i++)
        {
            string text = Fill(options.TextTemplate, columns, rows[i], missing);
            string qrText = Fill(options.QrTemplate, columns, rows[i], missing).Trim();
            SvgImage? qr = null;
            if (qrText.Length > 0)
            {
                if (!qrCache.TryGetValue(qrText, out (SvgImage? Image, string? Problem) cached))
                {
                    cached = MakeQr(qrText);
                    qrCache[qrText] = cached;
                }

                qr = cached.Image;
                if (cached.Problem is not null)
                {
                    qrProblems.Add(string.Create(CultureInfo.InvariantCulture, $"Row {i + 1}: {cached.Problem}"));
                }
            }

            labels[offset + i] = new Filled(text, qr);
        }

        byte[] pdf = Document.Create(container =>
        {
            for (int sheet = 0; sheet < sheets; sheet++)
            {
                int first = sheet * perSheet;
                container.Page(page =>
                {
                    page.Size(PageSizes.A4);
                    page.Margin(0);
                    page.DefaultTextStyle(style => style.FontFamily(options.FontFamily).FontSize(options.FontSize).FontColor("#111827").LineHeight(1.2f));
                    page.Content()
                        .PaddingLeft(template.MarginLeft, Unit.Millimetre)
                        .PaddingTop(template.MarginTop, Unit.Millimetre)
                        .Column(column =>
                        {
                            column.Spacing(template.GapY, Unit.Millimetre);
                            for (int row = 0; row < template.Rows; row++)
                            {
                                int rowStart = first + (row * template.Columns);
                                column.Item().Height(template.LabelHeight, Unit.Millimetre).Row(cells =>
                                {
                                    cells.Spacing(template.GapX, Unit.Millimetre);
                                    for (int col = 0; col < template.Columns; col++)
                                    {
                                        int index = rowStart + col;
                                        Filled? label = index < labels.Length ? labels[index] : null;
                                        Cell(cells.ConstantItem(template.LabelWidth, Unit.Millimetre), template, options, label);
                                    }
                                });
                            }
                        });
                });
            }
        }).GeneratePdf();

        return new LabelOutcome(pdf, rows.Count, sheets, [.. missing.Distinct(StringComparer.OrdinalIgnoreCase)], qrProblems, truncated);
    }

    /// <summary>The text of <paramref name="template"/> with each <c>{column}</c> replaced; a name that is no column is added to <paramref name="missing"/> and left as typed.</summary>
    public static string Fill(string template, IReadOnlyDictionary<string, int> columns, IReadOnlyList<string> row, ICollection<string> missing)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(missing);
        return FieldPattern().Replace(template, match =>
        {
            string name = match.Groups[1].Value.Trim();
            if (columns.TryGetValue(name, out int index) && index < row.Count)
            {
                return row[index];
            }

            missing.Add(name);
            return match.Value;
        });
    }

    /// <summary>The names of the <c>{fields}</c> a template uses.</summary>
    public static IReadOnlyList<string> Fields(string template)
    {
        ArgumentNullException.ThrowIfNull(template);
        return [.. FieldPattern().Matches(template).Select(match => match.Groups[1].Value.Trim()).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    [GeneratedRegex(@"\{([^{}\r\n]+)\}", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex FieldPattern();

    private static (SvgImage? Image, string? Problem) MakeQr(string text)
    {
        try
        {
            return (SvgImage.FromText(QrCode.Encode(text).ToSvg()), null);
        }
        catch (QrCapacityException exception)
        {
            return (null, exception.Message);
        }
    }

    private static void Cell(IContainer cell, LabelTemplate template, LabelOptions options, Filled? label)
    {
        IContainer frame = options.ShowOutlines ? cell.Border(0.25f, "#9CA3AF") : cell;
        if (label is null)
        {
            frame.Text(" ");
            return;
        }

        float inner = Math.Min(template.LabelHeight, template.LabelWidth) - (2 * PaddingMillimetres);
        float qrSize = label.Qr is null ? 0 : Math.Min(inner, (template.LabelWidth / 2) - PaddingMillimetres);
        frame.Padding(PaddingMillimetres, Unit.Millimetre).Row(row =>
        {
            row.Spacing(PaddingMillimetres, Unit.Millimetre);
            row.RelativeItem().AlignMiddle().Text(Normalize(label.Text));
            if (label.Qr is not null)
            {
                row.ConstantItem(qrSize, Unit.Millimetre).AlignMiddle().Svg(label.Qr);
            }
        });
    }

    private static string Normalize(string text)
    {
        string trimmed = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim('\n');
        return trimmed.Length == 0 ? " " : trimmed;
    }

    private sealed record Filled(string Text, SvgImage? Qr);
}
