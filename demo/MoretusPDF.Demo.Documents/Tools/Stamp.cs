using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Demo.Documents.Overlay;
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>What a stamp is made of.</summary>
public enum StampKind
{
    /// <summary>Text, turned by an angle, in a colour with an opacity; centred or tiled over the page.</summary>
    Text,

    /// <summary>An image (PNG or JPEG) or an SVG drawing, at a preset position. A drawn signature is a PNG.</summary>
    Image,

    /// <summary>A signature typed in an italic face, at a preset position.</summary>
    TypedSignature,
}

/// <summary>Where a stamp goes on the page (the nine cells of a three by three grid).</summary>
public enum StampPlacement
{
    /// <summary>Top edge, left.</summary>
    TopLeft,

    /// <summary>Top edge, centre.</summary>
    TopCenter,

    /// <summary>Top edge, right.</summary>
    TopRight,

    /// <summary>Middle, left edge.</summary>
    MiddleLeft,

    /// <summary>Centre of the page.</summary>
    Center,

    /// <summary>Middle, right edge.</summary>
    MiddleRight,

    /// <summary>Bottom edge, left.</summary>
    BottomLeft,

    /// <summary>Bottom edge, centre.</summary>
    BottomCenter,

    /// <summary>Bottom edge, right.</summary>
    BottomRight,
}

/// <summary>What to stamp, and on which pages.</summary>
public sealed record StampOptions
{
    /// <summary>The longest stamp text, in characters.</summary>
    public const int MaxTextLength = 100;

    /// <summary>The smallest font size, in points.</summary>
    public const float MinFontSize = 6;

    /// <summary>The largest font size, in points.</summary>
    public const float MaxFontSize = 300;

    /// <summary>The smallest opacity.</summary>
    public const float MinOpacity = 0.05f;

    /// <summary>The smallest width of an image or a drawn signature, in points.</summary>
    public const float MinWidth = 20;

    /// <summary>The largest width of an image or a drawn signature, in points.</summary>
    public const float MaxWidth = 600;

    /// <summary>What to stamp.</summary>
    public StampKind Kind { get; init; } = StampKind.Text;

    /// <summary>The pages to stamp: <c>all</c> (or empty), or numbers and ranges such as <c>1-3,5</c>.</summary>
    public string Pages { get; init; } = "all";

    /// <summary>The watermark text, or the typed signature.</summary>
    public string Text { get; init; } = "CONFIDENTIAL";

    /// <summary>The size of the text, in points.</summary>
    public float FontSize { get; init; } = 72;

    /// <summary>The colour of the text, as <c>#RRGGBB</c>.</summary>
    public string Color { get; init; } = "#808080";

    /// <summary>The opacity of the text, from 0.05 to 1.</summary>
    public float Opacity { get; init; } = 0.3f;

    /// <summary>The angle of the watermark in degrees, counter-clockwise: 45 rises from the lower left to the upper right.</summary>
    public float Angle { get; init; } = 45;

    /// <summary>Repeats the watermark over the page instead of stamping its centre once.</summary>
    public bool Tiled { get; init; }

    /// <summary>The bytes of a PNG or JPEG image, for <see cref="StampKind.Image"/>.</summary>
    public byte[]? Image { get; init; }

    /// <summary>The markup of an SVG drawing, for <see cref="StampKind.Image"/>; used instead of <see cref="Image"/> when set.</summary>
    public string? Svg { get; init; }

    /// <summary>Where an image or a signature goes.</summary>
    public StampPlacement Placement { get; init; } = StampPlacement.BottomRight;

    /// <summary>The width of an image, in points; its height follows its proportions.</summary>
    public float Width { get; init; } = 160;
}

/// <summary>
/// Stamps text, an image or a signature onto the chosen pages of an existing PDF (<see cref="PageOverlay"/>). A
/// visual signature is only a picture: it proves nothing, and the pages are redrawn, so the source's links and form
/// fields are not kept.
/// </summary>
public static partial class Stamp
{
    /// <summary>The distance between a placed stamp and the edge of the page, in points.</summary>
    internal const float EdgeMargin = 24;

    private const int MaxTiles = 400;

    /// <summary>Returns a copy of <paramref name="pdf"/> with the stamp of <paramref name="options"/> on its selected pages.</summary>
    /// <exception cref="InvalidDataException">The bytes are not a readable PDF, or the image is not one.</exception>
    /// <exception cref="ArgumentException">The options are not valid (see the message), or the page range is malformed or out of range.</exception>
    public static byte[] Create(byte[] pdf, StampOptions options)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        ArgumentNullException.ThrowIfNull(options);
        Validate(options);

        IReadOnlyList<PageDimensions> sizes = PageOverlay.Measure(pdf);
        IReadOnlySet<int> pages = ParsePages(options.Pages, sizes.Count);
        string textColor = WithOpacity(options.Color, options.Kind == StampKind.Text ? options.Opacity : 1);
        SvgImage? svg = options.Kind == StampKind.Image && !string.IsNullOrWhiteSpace(options.Svg) ? SvgImage.FromText(options.Svg) : null;
        Image? image = options.Kind == StampKind.Image && svg is null ? Infrastructure.Image.FromBinaryData(options.Image!) : null;

        return PageOverlay.Apply(pdf, (container, pageNumber, _) =>
        {
            if (!pages.Contains(pageNumber))
            {
                return;
            }

            PageDimensions size = sizes[pageNumber - 1];
            switch (options.Kind)
            {
                case StampKind.Text:
                    DrawWatermark(container, size, options, textColor);
                    break;
                case StampKind.TypedSignature:
                    Place(container, options.Placement).Text(options.Text).FontFamily(DemoFonts.Roboto).Italic().FontSize(options.FontSize).FontColor(textColor);
                    break;
                default:
                    // The width asked for, kept inside the page; FitArea also keeps a tall image inside the page's height.
                    float width = Math.Min(options.Width, Math.Max(StampOptions.MinWidth, Math.Min(size.Width, size.Height) - (2 * EdgeMargin)));
                    IContainer slot = Place(container, options.Placement).Width(width);
                    if (svg is not null)
                    {
                        slot.Svg(svg).FitArea();
                    }
                    else
                    {
                        slot.Image(image!).FitArea();
                    }

                    break;
            }
        });
    }

    /// <summary>
    /// The pages a range selects: <c>all</c> (or empty) is every page; otherwise numbers and ranges separated by commas
    /// (<c>1-3,5</c>), in any order, overlaps allowed.
    /// </summary>
    /// <param name="range">The text typed by the user.</param>
    /// <param name="pageCount">The number of pages of the PDF.</param>
    /// <exception cref="ArgumentException">The text is malformed, or names a page the PDF does not have.</exception>
    public static IReadOnlySet<int> ParsePages(string? range, int pageCount)
    {
        string text = (range ?? string.Empty).Trim();
        HashSet<int> pages = [];
        if (text.Length == 0 || text.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            for (int page = 1; page <= pageCount; page++)
            {
                pages.Add(page);
            }

            return pages;
        }

        foreach (string part in text.Split(','))
        {
            Match match = PagePart().Match(part.Trim());
            if (!match.Success || !int.TryParse(match.Groups[1].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out int first))
            {
                throw new ArgumentException($"\"{part.Trim()}\" is not a page or a range. Write pages like 1-3,5 or all.", nameof(range));
            }

            int last = first;
            if (match.Groups[2].Success && !int.TryParse(match.Groups[2].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture, out last))
            {
                throw new ArgumentException($"\"{part.Trim()}\" is not a range. Write pages like 1-3,5 or all.", nameof(range));
            }

            if (first < 1 || last < first)
            {
                throw new ArgumentException($"\"{part.Trim()}\" is not a valid range: pages start at 1 and ranges go upwards.", nameof(range));
            }

            if (last > pageCount)
            {
                throw new ArgumentException($"Page {last} does not exist: this PDF has {pageCount} {(pageCount == 1 ? "page" : "pages")}.", nameof(range));
            }

            for (int page = first; page <= last; page++)
            {
                pages.Add(page);
            }
        }

        return pages;
    }

    /// <summary>"#AARRGGBB": the colour with the opacity as its alpha.</summary>
    internal static string WithOpacity(string color, float opacity)
    {
        byte alpha = (byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255);
        return alpha == 255 ? color : "#" + alpha.ToString("X2", CultureInfo.InvariantCulture) + color[1..];
    }

    /// <summary>The centres of the tiles of a tiled watermark, in page coordinates from the top left.</summary>
    internal static IReadOnlyList<(float X, float Y)> TileCentres(PageDimensions size, string text, float fontSize, float angle)
    {
        (float boxWidth, float boxHeight) = TextBox(text, fontSize);
        (float width, float height) = RotatedBounds(boxWidth, boxHeight, angle);
        float cellWidth = width + fontSize;
        float cellHeight = height + fontSize;
        int columns = (int)Math.Floor(size.Width / cellWidth);
        int rows = (int)Math.Floor(size.Height / cellHeight);
        if (columns < 1 || rows < 1)
        {
            return [(size.Width / 2, size.Height / 2)];
        }

        while (columns * rows > MaxTiles)
        {
            columns = Math.Max(1, columns / 2);
            rows = Math.Max(1, rows / 2);
        }

        List<(float, float)> centres = [];
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
            {
                centres.Add(((column + 0.5f) * size.Width / columns, (row + 0.5f) * size.Height / rows));
            }
        }

        return centres;
    }

    /// <summary>A generous estimate of the box the text takes, in points.</summary>
    internal static (float Width, float Height) TextBox(string text, float fontSize) => (Math.Max(1, text.Length) * fontSize * 0.62f, fontSize * 1.4f);

    /// <summary>The width and height of the box that holds a <paramref name="width"/> by <paramref name="height"/> rectangle turned by <paramref name="angle"/> degrees.</summary>
    internal static (float Width, float Height) RotatedBounds(float width, float height, float angle)
    {
        double radians = angle * Math.PI / 180;
        double cos = Math.Abs(Math.Cos(radians));
        double sin = Math.Abs(Math.Sin(radians));
        return ((float)((width * cos) + (height * sin)), (float)((width * sin) + (height * cos)));
    }

    private static void DrawWatermark(IContainer container, PageDimensions size, StampOptions options, string color)
    {
        IReadOnlyList<(float X, float Y)> centres = options.Tiled
            ? TileCentres(size, options.Text, options.FontSize, options.Angle)
            : [(size.Width / 2, size.Height / 2)];

        // Each tile is a box turned about its own centre: the box is moved to the tile's centre, turned (Rotate pivots on
        // the top left of what it holds, without changing the layout) and shifted back by half its size. The text is
        // centred in a box wider than any line, so its length does not matter.
        float boxWidth = Math.Max(TextBox(options.Text, options.FontSize).Width, 1) + options.FontSize;
        float boxHeight = options.FontSize * 1.6f;
        container.Layers(layers =>
        {
            layers.PrimaryLayer().Width(size.Width).Height(size.Height);
            foreach ((float x, float y) in centres)
            {
                layers.Layer()
                    .TranslateX(x).TranslateY(y)
                    .Unconstrained()
                    .Rotate(-options.Angle)
                    .TranslateX(-boxWidth / 2).TranslateY(-boxHeight / 2)
                    .Width(boxWidth).Height(boxHeight)
                    .AlignCenter().AlignMiddle()
                    .Text(options.Text).FontFamily(DemoFonts.Roboto).FontSize(options.FontSize).FontColor(color);
            }
        });
    }

    private static IContainer Place(IContainer container, StampPlacement placement)
    {
        IContainer item = container.Padding(EdgeMargin);
        item = placement switch
        {
            StampPlacement.TopLeft or StampPlacement.TopCenter or StampPlacement.TopRight => item.AlignTop(),
            StampPlacement.BottomLeft or StampPlacement.BottomCenter or StampPlacement.BottomRight => item.AlignBottom(),
            _ => item.AlignMiddle(),
        };
        return placement switch
        {
            StampPlacement.TopLeft or StampPlacement.MiddleLeft or StampPlacement.BottomLeft => item.AlignLeft(),
            StampPlacement.TopRight or StampPlacement.MiddleRight or StampPlacement.BottomRight => item.AlignRight(),
            _ => item.AlignCenter(),
        };
    }

    private static void Validate(StampOptions options)
    {
        switch (options.Kind)
        {
            case StampKind.Text or StampKind.TypedSignature:
                if (string.IsNullOrWhiteSpace(options.Text))
                {
                    throw new ArgumentException("Type the text to stamp.", nameof(options));
                }

                if (options.Text.Length > StampOptions.MaxTextLength)
                {
                    throw new ArgumentException("The text can have at most 100 characters.", nameof(options));
                }

                if (!(options.FontSize is >= StampOptions.MinFontSize and <= StampOptions.MaxFontSize))
                {
                    throw new ArgumentException("The font size must be between 6 and 300 points.", nameof(options));
                }

                if (!HexColor().IsMatch(options.Color ?? string.Empty))
                {
                    throw new ArgumentException("The colour must be written as #RRGGBB.", nameof(options));
                }

                if (options.Kind == StampKind.Text
                    && (!(options.Opacity is >= StampOptions.MinOpacity and <= 1) || !float.IsFinite(options.Angle) || Math.Abs(options.Angle) > 360))
                {
                    throw new ArgumentException("The opacity must be between 0.05 and 1, and the angle between -360 and 360 degrees.", nameof(options));
                }

                break;
            default:
                if ((options.Image is not { Length: > 0 }) && string.IsNullOrWhiteSpace(options.Svg))
                {
                    throw new ArgumentException("Choose an image or draw a signature first.", nameof(options));
                }

                if (!(options.Width is >= StampOptions.MinWidth and <= StampOptions.MaxWidth))
                {
                    throw new ArgumentException("The width must be between 20 and 600 points.", nameof(options));
                }

                break;
        }
    }

    /// <summary>
    /// The C# that does what <see cref="Create"/> does with these options, for the page's code panel. It uses the
    /// library directly: <c>PdfPage</c> draws a page of the source, <c>Layers</c> puts the stamp over it.
    /// </summary>
    public static string Source(StampOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        string pages = string.IsNullOrWhiteSpace(options.Pages) ? "all" : options.Pages.Trim();
        StringBuilder code = new();
        code.AppendLine("using MoretusPDF.Fluent;");
        code.AppendLine("using MoretusPDF.Helpers;");
        code.AppendLine("using MoretusPDF.Infrastructure;");
        code.AppendLine();
        code.AppendLine("// The size of every source page, read with PdfPig (see PageOverlay in the demo),");
        code.AppendLine("// and the pages to stamp (\"" + Escape(pages) + "\" as a set of page numbers).");
        code.AppendLine("PageSize[] sizes = ReadPageSizes(source);");
        code.AppendLine("HashSet<int> stamped = ParsePages(\"" + Escape(pages) + "\", sizes.Length);");
        code.AppendLine();
        code.AppendLine("byte[] result = Document.Create(document =>");
        code.AppendLine("{");
        code.AppendLine("    for (int number = 1; number <= sizes.Length; number++)");
        code.AppendLine("    {");
        code.AppendLine("        int pageNumber = number;");
        code.AppendLine("        document.Page(page =>");
        code.AppendLine("        {");
        code.AppendLine("            page.Size(sizes[pageNumber - 1]);");
        code.AppendLine("            page.Margin(0);");
        code.AppendLine("            page.Content().Layers(layers =>");
        code.AppendLine("            {");
        code.AppendLine("                layers.PrimaryLayer().PdfPage(source, pageNumber);");
        code.AppendLine("                if (!stamped.Contains(pageNumber))");
        code.AppendLine("                {");
        code.AppendLine("                    return;");
        code.AppendLine("                }");
        code.AppendLine();

        string size = options.FontSize.ToString("0.##", CultureInfo.InvariantCulture);
        string color = Quote(WithOpacity(HexColor().IsMatch(options.Color ?? string.Empty) ? options.Color! : "#808080", options.Kind == StampKind.Text ? options.Opacity : 1));
        string align = PlaceChain(options.Placement);
        switch (options.Kind)
        {
            case StampKind.Text:
                string angle = (-options.Angle).ToString("0.##", CultureInfo.InvariantCulture);
                (float textWidth, float textHeight) = TextBox(options.Text, options.FontSize);
                code.AppendLine("                // A box wider than the text, turned about its own centre: move it there, turn it, shift it back by half its size.");
                code.AppendLine("                float boxWidth = " + (textWidth + options.FontSize).ToString("0.##", CultureInfo.InvariantCulture) + "f, boxHeight = " + (options.FontSize * 1.6f).ToString("0.##", CultureInfo.InvariantCulture) + "f;");
                code.AppendLine(options.Tiled
                    ? "                foreach ((float x, float y) in TileCentres(sizes[pageNumber - 1], boxWidth, boxHeight, " + angle + "f)) // a grid of tiles that fit the page"
                    : "                (float x, float y) = (sizes[pageNumber - 1].Width / 2, sizes[pageNumber - 1].Height / 2);");
                if (options.Tiled)
                {
                    code.AppendLine("                {");
                }

                string indent = options.Tiled ? "    " : string.Empty;
                code.AppendLine(indent + "                layers.Layer().TranslateX(x).TranslateY(y).Unconstrained().Rotate(" + angle + "f)");
                code.AppendLine(indent + "                    .TranslateX(-boxWidth / 2).TranslateY(-boxHeight / 2).Width(boxWidth).Height(boxHeight)");
                code.AppendLine(indent + "                    .AlignCenter().AlignMiddle()");
                code.AppendLine(indent + "                    .Text(" + Quote(options.Text) + ").FontFamily(\"" + DemoFonts.Roboto + "\").FontSize(" + size + ").FontColor(" + color + ");");
                if (options.Tiled)
                {
                    code.AppendLine("                }");
                }

                break;
            case StampKind.TypedSignature:
                code.AppendLine("                layers.Layer().Padding(" + EdgeMargin.ToString(CultureInfo.InvariantCulture) + ")" + align);
                code.AppendLine("                    .Text(" + Quote(options.Text) + ").FontFamily(\"" + DemoFonts.Roboto + "\").Italic().FontSize(" + size + ").FontColor(" + color + ");");
                break;
            default:
                string width = options.Width.ToString("0.##", CultureInfo.InvariantCulture);
                bool svg = !string.IsNullOrWhiteSpace(options.Svg);
                code.AppendLine("                layers.Layer().Padding(" + EdgeMargin.ToString(CultureInfo.InvariantCulture) + ")" + align + ".Width(" + width + ")");
                code.AppendLine(svg ? "                    .Svg(stampSvg).FitArea();" : "                    .Image(stampImage).FitArea();");
                break;
        }

        code.AppendLine("            });");
        code.AppendLine("        });");
        code.AppendLine("    }");
        code.AppendLine("}).GeneratePdf();");
        return code.ToString();
    }

    private static string PlaceChain(StampPlacement placement)
    {
        string vertical = placement switch
        {
            StampPlacement.TopLeft or StampPlacement.TopCenter or StampPlacement.TopRight => ".AlignTop()",
            StampPlacement.BottomLeft or StampPlacement.BottomCenter or StampPlacement.BottomRight => ".AlignBottom()",
            _ => ".AlignMiddle()",
        };
        string horizontal = placement switch
        {
            StampPlacement.TopLeft or StampPlacement.MiddleLeft or StampPlacement.BottomLeft => ".AlignLeft()",
            StampPlacement.TopRight or StampPlacement.MiddleRight or StampPlacement.BottomRight => ".AlignRight()",
            _ => ".AlignCenter()",
        };
        return vertical + horizontal;
    }

    private static string Quote(string text) => "\"" + Escape(text) + "\"";

    private static string Escape(string text) => text
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("\"", "\\\"", StringComparison.Ordinal)
        .Replace("\r", "\\r", StringComparison.Ordinal)
        .Replace("\n", "\\n", StringComparison.Ordinal);

    [GeneratedRegex(@"^(\d{1,9})(?:\s*-\s*(\d{1,9}))?$")]
    private static partial Regex PagePart();

    [GeneratedRegex(@"^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexColor();
}
