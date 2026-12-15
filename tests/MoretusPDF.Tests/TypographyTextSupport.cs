using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics;

namespace MoretusPDF.Tests;

/// <summary>Helpers of the text layout tests: visible letters grouped into lines, filled rectangles.</summary>
internal static class TextLayout
{
    /// <summary>Right edge of the content area of <see cref="Typography.Render"/> with its default 500 pt page.</summary>
    public const float Right = 500 - Typography.Margin;

    /// <summary>Visible letters (no space glyph) of one page, grouped by baseline from top to bottom, each line sorted by x.</summary>
    public static List<List<Letter>> Lines(byte[] pdf, int page = 1)
    {
        using PdfDocument document = PdfDocument.Open(pdf);
        return Lines(document.GetPage(page).Letters);
    }

    public static List<List<Letter>> Lines(IEnumerable<Letter> letters) =>
        [.. letters
            .Where(l => !string.IsNullOrWhiteSpace(l.Value))
            .GroupBy(l => Math.Round(l.StartBaseLine.Y, 1))
            .OrderByDescending(g => g.Key)
            .Select(g => g.OrderBy(l => l.StartBaseLine.X).ToList())];

    public static string Text(List<Letter> line) => string.Concat(line.Select(l => l.Value));

    public static int PageCount(byte[] pdf)
    {
        using PdfDocument document = PdfDocument.Open(pdf);
        return document.NumberOfPages;
    }

    /// <summary>Every filled path of a page as its bounding box and RGB fill colour (0-255).</summary>
    public static List<(PdfRectangle Box, (int R, int G, int B) Color)> Fills(byte[] pdf, int page = 1)
    {
        using PdfDocument document = PdfDocument.Open(pdf);
        List<(PdfRectangle, (int, int, int))> fills = [];
        foreach (PdfPath path in document.GetPage(page).Paths.Where(p => p.IsFilled))
        {
            (double r, double g, double b) = path.FillColor?.ToRGBValues() ?? (0, 0, 0);
            fills.Add((path.GetBoundingRectangle()!.Value, ((int)Math.Round(r * 255), (int)Math.Round(g * 255), (int)Math.Round(b * 255))));
        }

        return fills;
    }

    /// <summary>Asserts that <paramref name="inner"/> lies inside <paramref name="outer"/> (with a tolerance).</summary>
    public static void Inside(PdfRectangle inner, PdfRectangle outer, double tolerance = 0.05)
    {
        Assert.True(inner.Left >= outer.Left - tolerance && inner.Right <= outer.Right + tolerance && inner.Bottom >= outer.Bottom - tolerance && inner.Top <= outer.Top + tolerance,
            $"{Describe(inner)} is not inside {Describe(outer)}");
    }

    public static string Describe(PdfRectangle r) => FormattableString.Invariant($"[{r.Left:0.###} {r.Bottom:0.###} {r.Right:0.###} {r.Top:0.###}]");

}
