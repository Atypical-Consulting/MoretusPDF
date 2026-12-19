using System.Text.RegularExpressions;
using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Demo.Documents.Overlay;
using MoretusPDF.Demo.Documents.Tools;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using PageSize = MoretusPDF.Infrastructure.PageSize;

namespace MoretusPDF.Demo.Tests.Tools;

public sealed class StampTests
{
    private const string Svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"100\" height=\"40\" viewBox=\"0 0 100 40\"><rect width=\"100\" height=\"40\" fill=\"#C62828\"/></svg>";

    private static byte[] Source(int pages, PageSize? size = null) => Document.Create(container =>
    {
        for (int i = 1; i <= pages; i++)
        {
            int number = i;
            container.Page(page =>
            {
                page.Size(size ?? PageSizes.A4);
                page.Margin(40);
                page.DefaultTextStyle(style => style.FontFamily(DemoFonts.Roboto).FontSize(14));
                page.Content().Text("Body " + number);
            });
        }
    }).GeneratePdf();

    private static byte[] Png() => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "logo-rgba.png"));

    private static byte[] Run(byte[] pdf, StampOptions options, string name)
    {
        byte[] result = Stamp.Create(pdf, options);
        PdfValidation.Validate(result, name);
        return result;
    }

    [Fact]
    public void A_text_watermark_is_on_the_pages_of_the_range_only()
    {
        byte[] result = Run(Source(5), new StampOptions { Text = "DRAFT", Pages = "2-3,5" }, "stamp-range");

        IReadOnlyList<string> pages = PdfText.Pages(result);

        Assert.Equal(5, pages.Count);
        Assert.Equal([false, true, true, false, true], pages.Select(page => page.Contains("DRAFT", StringComparison.Ordinal)));
        Assert.All(pages, page => Assert.Contains("Body", page, StringComparison.Ordinal));
    }

    [Fact]
    public void All_and_empty_stamp_every_page()
    {
        foreach (string range in new[] { "all", "ALL", "", "  " })
        {
            byte[] result = Stamp.Create(Source(3), new StampOptions { Text = "DRAFT", Pages = range });

            Assert.All(PdfText.Pages(result), page => Assert.Contains("DRAFT", page, StringComparison.Ordinal));
        }
    }

    [Fact]
    public void The_watermark_is_turned_by_the_angle_and_drawn_with_the_opacity()
    {
        byte[] result = Run(Source(1), new StampOptions { Text = "DRAFT", Angle = 45, Opacity = 0.3f }, "stamp-angle");

        using PdfDocument document = PdfText.Open(result);
        Page page = document.GetPage(1);
        Letter[] letters = [.. page.Letters.Where(letter => "DRAFT".Contains(letter.Value, StringComparison.Ordinal) && letter.PointSize > 40)];

        Assert.Equal(5, letters.Length);
        Assert.True(letters[^1].BoundingBox.Centroid.Y > letters[0].BoundingBox.Centroid.Y, "rises to the right");
        Assert.Matches(new Regex(@"/ca 0\.298 /CA 0\.298"), System.Text.Encoding.Latin1.GetString(result));
    }

    [Fact]
    public void A_centred_watermark_is_centred_on_the_page()
    {
        byte[] result = Run(Source(1), new StampOptions { Text = "DRAFT", Angle = 0 }, "stamp-centre");

        using PdfDocument document = PdfText.Open(result);
        Page page = document.GetPage(1);
        Letter[] letters = [.. page.Letters.Where(letter => letter.PointSize > 40)];
        double left = letters.Min(letter => letter.BoundingBox.Left);
        double right = letters.Max(letter => letter.BoundingBox.Right);

        Assert.InRange((left + right) / 2, (page.Width / 2) - 3, (page.Width / 2) + 3);
        Assert.InRange(letters.Average(letter => letter.BoundingBox.Centroid.Y), (page.Height / 2) - 40, (page.Height / 2) + 40);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(45)]
    [InlineData(90)]
    public void Tiled_text_repeats_without_leaving_the_page(int angle)
    {
        byte[] result = Run(Source(1), new StampOptions { Text = "COPY", FontSize = 30, Angle = angle, Tiled = true }, "stamp-tiled-" + angle);

        using PdfDocument document = PdfText.Open(result);
        Page page = document.GetPage(1);
        string text = page.Text;
        int tiles = Regex.Matches(text, "COPY").Count;

        Assert.True(tiles >= 4, $"{tiles} tiles");
        foreach (Letter letter in page.Letters.Where(letter => letter.PointSize > 20))
        {
            Assert.InRange(letter.BoundingBox.Left, -1, page.Width + 1);
            Assert.InRange(letter.BoundingBox.Right, -1, page.Width + 1);
            Assert.InRange(letter.BoundingBox.Bottom, -1, page.Height + 1);
            Assert.InRange(letter.BoundingBox.Top, -1, page.Height + 1);
        }
    }

    [Fact]
    public void Tiled_text_too_big_for_the_page_falls_back_to_one_centred_tile()
    {
        byte[] result = Run(Source(1, new PageSize(200, 200)), new StampOptions { Text = "CONFIDENTIAL", FontSize = 100, Tiled = true }, "stamp-tiled-big");

        Assert.Single(Regex.Matches(PdfText.All(result), "CONFIDENTIAL"));
    }

    [Fact]
    public void Tile_centres_stay_inside_the_page()
    {
        PageDimensions size = new(595, 842);

        IReadOnlyList<(float X, float Y)> centres = Stamp.TileCentres(size, "COPY", 30, 45);

        Assert.True(centres.Count > 1);
        Assert.All(centres, centre =>
        {
            Assert.InRange(centre.X, 0, size.Width);
            Assert.InRange(centre.Y, 0, size.Height);
        });
    }

    [Theory]
    [InlineData(StampPlacement.TopLeft)]
    [InlineData(StampPlacement.Center)]
    [InlineData(StampPlacement.BottomRight)]
    public void A_png_stamp_is_drawn_once_at_its_position_and_width(StampPlacement placement)
    {
        byte[] result = Run(Source(2), new StampOptions { Kind = StampKind.Image, Image = Png(), Placement = placement, Width = 100, Pages = "2" }, "stamp-png-" + placement);

        using PdfDocument document = PdfText.Open(result);
        IReadOnlyList<int> counts = PdfText.ImageCounts(result);
        IPdfImage image = document.GetPage(2).GetImages().Single();
        Page page = document.GetPage(2);

        Assert.Equal([0, 1], counts);
        Assert.InRange(image.BoundingBox.Width, 99, 101);
        double x = image.BoundingBox.Centroid.X;
        double y = image.BoundingBox.Centroid.Y;
        switch (placement)
        {
            case StampPlacement.TopLeft:
                Assert.True(x < page.Width / 3 && y > page.Height * 2 / 3);
                break;
            case StampPlacement.BottomRight:
                Assert.True(x > page.Width * 2 / 3 && y < page.Height / 3);
                break;
            default:
                Assert.InRange(x, (page.Width / 2) - 2, (page.Width / 2) + 2);
                Assert.InRange(y, (page.Height / 2) - 2, (page.Height / 2) + 2);
                break;
        }
    }

    [Fact]
    public void A_tall_image_stays_inside_the_page()
    {
        byte[] result = Run(Source(1), new StampOptions { Kind = StampKind.Image, Image = TallPng(), Placement = StampPlacement.BottomRight, Width = 160 }, "stamp-tall");

        using PdfDocument document = PdfText.Open(result);
        Page page = document.GetPage(1);
        IPdfImage image = Assert.Single(page.GetImages());

        Assert.InRange(image.BoundingBox.Bottom, -1, page.Height);
        Assert.InRange(image.BoundingBox.Top, 0, page.Height + 1);
        Assert.InRange(image.BoundingBox.Right, 0, page.Width + 1);
        Assert.True(image.BoundingBox.Right > page.Width * 2 / 3);
    }

    /// <summary>A 50 by 500 pixel PNG: a tall picture, for the page's height to matter.</summary>
    private static byte[] TallPng()
    {
        const int width = 50;
        const int height = 500;
        using MemoryStream raw = new();
        using (System.IO.Compression.ZLibStream zlib = new(raw, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
        {
            byte[] row = new byte[1 + (width * 3)];
            for (int i = 1; i < row.Length; i += 3)
            {
                row[i] = 200;
            }

            for (int y = 0; y < height; y++)
            {
                zlib.Write(row);
            }
        }

        using MemoryStream png = new();
        png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        Chunk(png, "IHDR", [0, 0, 0, width, 0, 0, 0x01, 0xF4, 8, 2, 0, 0, 0]);
        Chunk(png, "IDAT", raw.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();

        static byte[] BigEndian(uint value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

        static void Chunk(Stream stream, string type, byte[] data)
        {
            byte[] name = System.Text.Encoding.ASCII.GetBytes(type);
            stream.Write(BigEndian((uint)data.Length));
            stream.Write(name);
            stream.Write(data);
            uint crc = 0xFFFFFFFF;
            foreach (byte b in name.Concat(data))
            {
                crc ^= b;
                for (int k = 0; k < 8; k++)
                {
                    crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
                }
            }

            stream.Write(BigEndian(~crc));
        }
    }

    [Fact]
    public void An_svg_stamp_is_drawn_as_vectors()
    {
        byte[] result = Run(Source(1), new StampOptions { Kind = StampKind.Image, Svg = Svg, Placement = StampPlacement.TopRight, Width = 120 }, "stamp-svg");

        Assert.Contains("Body", PdfText.All(result), StringComparison.Ordinal);
        Assert.Single(PdfText.Pages(result));
    }

    [Fact]
    public void A_typed_signature_is_drawn_at_its_position_on_the_chosen_pages()
    {
        byte[] result = Run(Source(3), new StampOptions { Kind = StampKind.TypedSignature, Text = "Jane Doe", FontSize = 28, Color = "#1A237E", Placement = StampPlacement.BottomLeft, Pages = "1,3" }, "stamp-typed");

        IReadOnlyList<string> pages = PdfText.Pages(result);

        Assert.Equal([true, false, true], pages.Select(page => page.Contains("Jane Doe", StringComparison.Ordinal)));
        using PdfDocument document = PdfText.Open(result);
        Letter first = document.GetPage(1).Letters.First(letter => letter.PointSize > 20);
        Assert.True(first.BoundingBox.Left < 100 && first.BoundingBox.Bottom < 100);
    }

    [Fact]
    public void Pages_are_stamped_at_their_own_size()
    {
        byte[] source = Document.Create(container =>
        {
            foreach (PageSize size in new[] { PageSizes.A4, PageSizes.A5.Landscape() })
            {
                container.Page(page =>
                {
                    page.Size(size);
                    page.Content().Text("x");
                });
            }
        }).GeneratePdf();

        byte[] result = Run(source, new StampOptions { Text = "DRAFT", Angle = 0 }, "stamp-sizes");

        using PdfDocument document = PdfText.Open(result);
        foreach (Page page in document.GetPages())
        {
            Letter[] letters = [.. page.Letters.Where(letter => letter.PointSize > 40)];
            Assert.InRange((letters.Min(l => l.BoundingBox.Left) + letters.Max(l => l.BoundingBox.Right)) / 2, (page.Width / 2) - 3, (page.Width / 2) + 3);
        }
    }

    [Fact]
    public void The_output_is_deterministic()
    {
        StampOptions options = new() { Text = "DRAFT", Tiled = true, Pages = "1-2" };

        Assert.Equal(Stamp.Create(Source(2), options), Stamp.Create(Source(2), options));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("4")]
    [InlineData("1-9")]
    [InlineData("3-1")]
    [InlineData("a")]
    [InlineData("1,,2")]
    [InlineData("-2")]
    public void A_bad_page_range_is_refused_with_a_message(string range)
    {
        ArgumentException exception = Assert.Throws<ArgumentException>(() => Stamp.Create(Source(3), new StampOptions { Pages = range }));

        Assert.False(string.IsNullOrWhiteSpace(exception.Message));
    }

    [Fact]
    public void A_page_range_message_is_shown_as_it_is_without_a_parameter_suffix()
    {
        // The page shows Message to the user: a paramName would append "(Parameter 'range')", or a raw resource key in WebAssembly.
        ArgumentException exception = Assert.Throws<ArgumentException>(() => Stamp.ParsePages("5", 3));

        Assert.Equal("Page 5 does not exist: this PDF has 3 pages.", exception.Message);
    }

    [Fact]
    public void Ranges_may_overlap_and_come_in_any_order()
    {
        Assert.Equal([1, 2, 3, 5], Stamp.ParsePages("5, 1-2 ,2-3", 5).Order());
    }

    [Fact]
    public void Bad_options_are_refused()
    {
        byte[] pdf = Source(1);

        Assert.Throws<ArgumentException>(() => Stamp.Create(pdf, new StampOptions { Text = " " }));
        Assert.Throws<ArgumentException>(() => Stamp.Create(pdf, new StampOptions { Text = new string('x', 101) }));
        Assert.Throws<ArgumentException>(() => Stamp.Create(pdf, new StampOptions { FontSize = 5 }));
        Assert.Throws<ArgumentException>(() => Stamp.Create(pdf, new StampOptions { Opacity = 0 }));
        Assert.Throws<ArgumentException>(() => Stamp.Create(pdf, new StampOptions { Color = "red" }));
        Assert.Throws<ArgumentException>(() => Stamp.Create(pdf, new StampOptions { Kind = StampKind.Image }));
        Assert.Throws<ArgumentException>(() => Stamp.Create(pdf, new StampOptions { Kind = StampKind.Image, Image = Png(), Width = 5 }));
    }

    [Fact]
    public void Bytes_that_are_not_a_pdf_or_not_an_image_are_refused()
    {
        Assert.Throws<InvalidDataException>(() => Stamp.Create([1, 2, 3], new StampOptions()));
        Assert.ThrowsAny<Exception>(() => Stamp.Create(Source(1), new StampOptions { Kind = StampKind.Image, Image = [1, 2, 3] }));
    }

    [Fact]
    public void The_code_panel_follows_the_options()
    {
        string text = Stamp.Source(new StampOptions { Text = "TOP \"SECRET\"", Angle = 30, Tiled = true, Pages = "1-3" });
        string signature = Stamp.Source(new StampOptions { Kind = StampKind.TypedSignature, Text = "Jane", Placement = StampPlacement.TopLeft });
        string image = Stamp.Source(new StampOptions { Kind = StampKind.Image, Image = Png(), Width = 90, Placement = StampPlacement.Center });

        Assert.Contains("TOP \\\"SECRET\\\"", text, StringComparison.Ordinal);
        Assert.Contains("Rotate(-30f)", text, StringComparison.Ordinal);
        Assert.Contains("TileCentres", text, StringComparison.Ordinal);
        Assert.Contains("\"1-3\"", text, StringComparison.Ordinal);
        Assert.Contains(".AlignTop().AlignLeft()", signature, StringComparison.Ordinal);
        Assert.Contains(".Italic()", signature, StringComparison.Ordinal);
        Assert.Contains(".Image(stampImage).FitArea()", image, StringComparison.Ordinal);
        Assert.Contains(".Width(90)", image, StringComparison.Ordinal);
    }
}
