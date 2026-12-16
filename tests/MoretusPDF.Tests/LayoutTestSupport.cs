using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics;
using UglyToad.PdfPig.Graphics.Operations;

namespace MoretusPDF.Tests;

/// <summary>A word as drawn: page (1-based), baseline start/end and ink box, in top-left page coordinates.</summary>
internal sealed record PlacedWord(int Page, string Text, double Left, double Right, double Baseline, double Top, double Bottom, IReadOnlyList<Letter> Letters);

/// <summary>A filled rectangle (a Background), in top-left page coordinates.</summary>
internal sealed record PlacedRect(int Page, string Color, double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;

    public double Bottom => Top + Height;
}

/// <summary>Reads back where things landed in a generated PDF, for the layout track's tests.</summary>
internal static class Placed
{
    public const double Tolerance = 0.02;

    /// <summary>A simple test page: 300 x 400 pt, 20 pt margins, so the content area is 260 x 360 at (20, 20).</summary>
    public static byte[] Page(Action<IContainer> content, Action<PageDescriptor>? configure = null)
    {
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(300, 400);
            page.Margin(20);
            configure?.Invoke(page);
            content(page.Content());
        })).GeneratePdf();
        return pdf;
    }

    /// <summary>Words, split on spaces and on text-showing operations, in drawing order.</summary>
    public static List<PlacedWord> Words(byte[] pdf)
    {
        using PdfDocument document = PdfDocument.Open(pdf);
        List<PlacedWord> words = [];
        foreach (Page page in document.GetPages())
        {
            List<Letter> current = [];
            foreach (Letter letter in page.Letters)
            {
                if (current.Count > 0 && (letter.Value == " " || letter.TextSequence != current[^1].TextSequence))
                {
                    words.Add(Word(page, current));
                    current = [];
                }

                if (letter.Value != " ")
                {
                    current.Add(letter);
                }
            }

            if (current.Count > 0)
            {
                words.Add(Word(page, current));
            }
        }

        return words;
    }

    /// <summary>The only word with this text; fails if it is missing or duplicated.</summary>
    public static PlacedWord Single(this List<PlacedWord> words, string text)
    {
        List<PlacedWord> found = [.. words.Where(w => w.Text == text)];
        Assert.True(found.Count == 1, $"'{text}' expected exactly once, found {found.Count} time(s).");
        return found[0];
    }

    public static List<PlacedRect> Rects(byte[] pdf)
    {
        using PdfDocument document = PdfDocument.Open(pdf);
        List<PlacedRect> rects = [];
        foreach (Page page in document.GetPages())
        {
            foreach (PdfPath path in page.Paths.Where(p => p.IsFilled && p.FillColor is not null))
            {
                PdfRectangle? box = path.GetBoundingRectangle();
                if (box is not PdfRectangle r)
                {
                    continue;
                }

                (double red, double green, double blue) = path.FillColor!.ToRGBValues();
                string color = $"#{To255(red):X2}{To255(green):X2}{To255(blue):X2}";
                rects.Add(new PlacedRect(page.Number, color, r.Left, page.Height - r.Top, r.Width, r.Height));
            }
        }

        return rects;
    }

    public static int PageCount(byte[] pdf)
    {
        using PdfDocument document = PdfDocument.Open(pdf);
        return document.NumberOfPages;
    }

    /// <summary>Every page saves and restores the graphics state in balanced pairs, never popping an empty stack.</summary>
    public static void AssertBalancedGraphicsState(byte[] pdf)
    {
        using PdfDocument document = PdfDocument.Open(pdf);
        foreach (Page page in document.GetPages())
        {
            int depth = 0;
            foreach (IGraphicsStateOperation operation in page.Operations)
            {
                depth += operation.Operator switch { "q" => 1, "Q" => -1, _ => 0 };
                Assert.True(depth >= 0, $"Q without q on page {page.Number}");
            }

            Assert.Equal(0, depth);
        }
    }

    /// <summary>Every glyph's ink lies inside the page content area (margins excluded).</summary>
    public static void AssertInsideContentArea(byte[] pdf, double width = 300, double height = 400, double margin = 20)
    {
        using PdfDocument document = PdfDocument.Open(pdf);
        foreach (Page page in document.GetPages())
        {
            foreach (Letter letter in page.Letters.Where(l => l.Value != " "))
            {
                PdfRectangle box = letter.BoundingBox;
                Assert.InRange(box.Left, margin - 0.5, width - margin + 0.5);
                Assert.InRange(box.Right, margin - 0.5, width - margin + 0.5);
                Assert.InRange(height - box.Top, margin - 0.5, height - margin + 0.5);
                Assert.InRange(height - box.Bottom, margin - 0.5, height - margin + 0.5);
            }
        }
    }

    private static int To255(double value) => (int)Math.Round(value * 255);

    private static PlacedWord Word(Page page, List<Letter> letters)
    {
        double top = letters.Min(l => page.Height - Math.Max(l.BoundingBox.Top, l.BoundingBox.Bottom));
        double bottom = letters.Max(l => page.Height - Math.Min(l.BoundingBox.Top, l.BoundingBox.Bottom));
        return new PlacedWord(
            page.Number,
            string.Concat(letters.Select(l => l.Value)),
            letters[0].StartBaseLine.X,
            letters[^1].EndBaseLine.X,
            page.Height - letters[0].StartBaseLine.Y,
            top,
            bottom,
            letters);
    }
}
