using MoretusPDF.Demo.Documents.Tools;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace MoretusPDF.Demo.Tests.Tools;

public sealed class ImagesToPdfTests
{
    private const float A4Width = 595.28f;
    private const float A4Height = 841.89f;
    private const float Mm = 72f / 25.4f;

    private static byte[] Asset(string name) => File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", name));

    private static ImageInput Png(string name = "logo.png") => new(name, Asset("logo-rgba.png"));

    private static ImageInput Jpeg(string name = "photo.jpg") => new(name, Asset("jpeg-rgb-baseline.jpg"));

    private static ImageInput Svg(string name, int width, int height) => new(name, System.Text.Encoding.UTF8.GetBytes(
        $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{width}\" height=\"{height}\" viewBox=\"0 0 {width} {height}\"><rect width=\"{width}\" height=\"{height}\" fill=\"#0F4C5C\"/></svg>"));

    private static ImageInput Wide(string name = "wide.svg") => Svg(name, 400, 200);

    private static ImageInput Tall(string name = "tall.svg") => Svg(name, 200, 400);

    private static IReadOnlyList<(double Width, double Height)> PageSizes(byte[] pdf)
    {
        using PdfDocument document = PdfText.Open(pdf);
        return [.. document.GetPages().Select(page => (page.Width, page.Height))];
    }

    private static ImagesToPdfOutcome Create(IReadOnlyList<ImageInput> inputs, ImagesToPdfOptions? options = null)
    {
        ImagesToPdfOutcome outcome = ImagesToPdf.Create(inputs, options ?? new ImagesToPdfOptions());
        PdfValidation.Validate(outcome.Pdf, $"images-to-pdf-{Guid.NewGuid():N}");
        return outcome;
    }

    [Fact]
    public void Three_images_make_three_pages_in_list_order()
    {
        ImageInput[] inputs = [Png(), Jpeg(), Wide()];

        ImagesToPdfOutcome outcome = Create(inputs, new ImagesToPdfOptions { Orientation = ImagesOrientation.Portrait });

        Assert.Equal(3, outcome.IncludedCount);
        Assert.Empty(outcome.Skipped);
        Assert.Equal([1, 1, 0], PdfText.ImageCounts(outcome.Pdf));
        Assert.Equal(3, PageSizes(outcome.Pdf).Count);
    }

    [Fact]
    public void Reordering_changes_the_page_order()
    {
        ImagesToPdfOptions options = new() { Orientation = ImagesOrientation.Portrait };

        Assert.Equal([1, 1, 0], PdfText.ImageCounts(Create([Png(), Jpeg(), Wide()], options).Pdf));
        Assert.Equal([0, 1, 1], PdfText.ImageCounts(Create([Wide(), Png(), Jpeg()], options).Pdf));
    }

    [Fact]
    public void A4_and_Letter_pages_have_their_own_media_box_and_orientation_turns_them()
    {
        ImageInput[] inputs = [Wide(), Tall()];

        IReadOnlyList<(double Width, double Height)> a4Auto = PageSizes(Create(inputs).Pdf);
        IReadOnlyList<(double Width, double Height)> letterPortrait = PageSizes(Create(inputs, new ImagesToPdfOptions { PageSize = ImagesPageSize.Letter, Orientation = ImagesOrientation.Portrait }).Pdf);
        IReadOnlyList<(double Width, double Height)> a4Landscape = PageSizes(Create(inputs, new ImagesToPdfOptions { Orientation = ImagesOrientation.Landscape }).Pdf);

        Assert.Equal(A4Height, a4Auto[0].Width, 0.01);
        Assert.Equal(A4Width, a4Auto[0].Height, 0.01);
        Assert.Equal(A4Width, a4Auto[1].Width, 0.01);
        Assert.All(letterPortrait, size => Assert.Equal((612d, 792d), (size.Width, size.Height)));
        Assert.All(a4Landscape, size => Assert.Equal(A4Height, size.Width, 0.01));
    }

    [Fact]
    public void Fit_to_image_makes_each_page_the_image_at_96_dpi_plus_margins()
    {
        ImagesToPdfOptions options = new() { PageSize = ImagesPageSize.FitToImage, MarginMillimetres = 5 };

        IReadOnlyList<(double Width, double Height)> sizes = PageSizes(Create([Wide(), Tall()], options).Pdf);

        double margin = 2 * 5 * Mm;
        Assert.Equal((300 + margin, 150 + margin), (sizes[0].Width, sizes[0].Height), new SizeComparer());
        Assert.Equal((150 + margin, 300 + margin), (sizes[1].Width, sizes[1].Height), new SizeComparer());
    }

    [Fact]
    public void A_huge_image_is_scaled_down_to_the_pdf_page_limit()
    {
        ImagesToPdfOptions options = new() { PageSize = ImagesPageSize.FitToImage, MarginMillimetres = 0 };

        (double Width, double Height) size = PageSizes(Create([Svg("huge.svg", 40000, 20000)], options).Pdf).Single();

        Assert.Equal(14400, size.Width, 0.01);
        Assert.Equal(7200, size.Height, 0.01);
    }

    [Fact]
    public void The_margin_applies_and_fit_keeps_the_aspect_ratio_inside_it()
    {
        ImagesToPdfOptions options = new() { Orientation = ImagesOrientation.Portrait, MarginMillimetres = 20, Fit = ImagesFit.Fit };

        using PdfDocument document = PdfText.Open(Create([new ImageInput("photo.jpg", Asset("jpeg-rgb-baseline.jpg"))], options).Pdf);
        Page page = document.GetPage(1);
        IPdfImage image = page.GetImages().Single();

        double margin = 20 * Mm;
        Assert.Equal(image.WidthInSamples / (double)image.HeightInSamples, image.BoundingBox.Width / image.BoundingBox.Height, 0.01);
        Assert.InRange(image.BoundingBox.Left, margin - 0.01, page.Width - margin + 0.01);
        Assert.InRange(image.BoundingBox.Right, margin - 0.01, page.Width - margin + 0.01);
        Assert.InRange(image.BoundingBox.Bottom, margin - 0.01, page.Height - margin + 0.01);
        Assert.InRange(image.BoundingBox.Top, margin - 0.01, page.Height - margin + 0.01);
        Assert.Equal(page.Width - (2 * margin), image.BoundingBox.Width, 0.5);
    }

    [Fact]
    public void Fill_covers_the_whole_area_inside_the_margins()
    {
        ImagesToPdfOptions options = new() { Orientation = ImagesOrientation.Portrait, MarginMillimetres = 10, Fit = ImagesFit.Fill };

        using PdfDocument document = PdfText.Open(Create([Jpeg()], options).Pdf);
        Page page = document.GetPage(1);
        IPdfImage image = page.GetImages().Single();

        double margin = 10 * Mm;
        Assert.Equal(page.Width - (2 * margin), image.BoundingBox.Width, 0.5);
        Assert.Equal(page.Height - (2 * margin), image.BoundingBox.Height, 0.5);
    }

    [Fact]
    public void A_corrupt_file_is_reported_by_name_with_a_reason_and_the_others_still_convert()
    {
        ImageInput corrupt = new("scan.png", [0x89, 0x50, 0x4E, 0x47, 1, 2, 3]);

        ImagesToPdfOutcome outcome = Create([Png(), corrupt, new ImageInput("notes.png", "plain text"u8.ToArray()), Jpeg()]);

        Assert.Equal(2, outcome.IncludedCount);
        Assert.Equal(["scan.png", "notes.png"], outcome.Skipped.Select(skip => skip.FileName));
        Assert.All(outcome.Skipped, skip => Assert.False(string.IsNullOrWhiteSpace(skip.Reason)));
        Assert.Equal(2, PageSizes(outcome.Pdf).Count);
    }

    [Fact]
    public void An_unusable_svg_is_reported_too()
    {
        ImageInput broken = new("broken.svg", "<svg><oops"u8.ToArray());

        ImagesToPdfOutcome outcome = Create([broken, Wide()]);

        Assert.Equal("broken.svg", outcome.Skipped.Single().FileName);
        Assert.Equal(1, outcome.IncludedCount);
    }

    [Fact]
    public void An_absurd_svg_size_is_reported_instead_of_breaking_the_page_size()
    {
        ImageInput absurd = new("absurd.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"1e400\" height=\"10\"><rect width=\"1\" height=\"1\"/></svg>"u8.ToArray());

        ImagesToPdfOutcome outcome = Create([absurd, Wide()], new ImagesToPdfOptions { PageSize = ImagesPageSize.FitToImage });

        Assert.Equal("absurd.svg", outcome.Skipped.Single().FileName);
        Assert.Equal(1, outcome.IncludedCount);
    }

    [Fact]
    public void When_nothing_can_be_used_it_says_why_per_file()
    {
        ImagesToPdfException exception = Assert.Throws<ImagesToPdfException>(() =>
            ImagesToPdf.Create([new ImageInput("a.png", [1, 2, 3]), new ImageInput("empty.png", [])], new ImagesToPdfOptions()));

        Assert.Equal(["a.png", "empty.png"], exception.Skipped.Select(skip => skip.FileName));
        Assert.Throws<ImagesToPdfException>(() => ImagesToPdf.Create([], new ImagesToPdfOptions()));
    }

    [Fact]
    public void An_svg_only_document_embeds_no_raster()
    {
        byte[] pdf = Create([Wide(), Tall()]).Pdf;

        Assert.Equal([0, 0], PdfText.ImageCounts(pdf));
    }

    [Theory]
    [InlineData(-1f)]
    [InlineData(51f)]
    [InlineData(float.NaN)]
    public void A_margin_out_of_range_is_refused(float margin) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ImagesToPdf.Create([Png()], new ImagesToPdfOptions { MarginMillimetres = margin }));

    [Fact]
    public void The_same_inputs_give_the_same_bytes()
    {
        ImagesToPdfOptions options = new() { PageSize = ImagesPageSize.FitToImage };

        Assert.Equal(Create([Png(), Wide()], options).Pdf, Create([Png(), Wide()], options).Pdf);
    }

    [Fact]
    public void The_samples_make_a_valid_pdf_with_the_damaged_file_named()
    {
        IReadOnlyList<ImageInput> samples = ImageSamples.Create();

        ImagesToPdfOutcome outcome = Create(samples);

        Assert.Equal(3, outcome.IncludedCount);
        Assert.Equal("scan-damaged.png", outcome.Skipped.Single().FileName);
        Assert.Equal([1, 0, 1], PdfText.ImageCounts(outcome.Pdf));
    }

    [Fact]
    public void The_code_lists_one_page_per_usable_file_with_the_settings_applied()
    {
        ImageInput[] inputs = [Png("a.png"), new ImageInput("bad.png", [1, 2]), Wide("b.svg")];

        string code = ImagesToPdfCode.Build(inputs, new ImagesToPdfOptions { PageSize = ImagesPageSize.Letter, Orientation = ImagesOrientation.Portrait, MarginMillimetres = 12.5f });

        Assert.Equal(2, code.Split("container.Page(", StringSplitOptions.None).Length - 1);
        Assert.Contains("page.Size(PageSizes.Letter);", code, StringComparison.Ordinal);
        Assert.Contains("page.Margin(12.5, Unit.Millimetre);", code, StringComparison.Ordinal);
        Assert.Contains("Image(File.ReadAllBytes(\"a.png\")).FitArea()", code, StringComparison.Ordinal);
        Assert.Contains("Svg(File.ReadAllText(\"b.svg\")).FitArea()", code, StringComparison.Ordinal);
        Assert.DoesNotContain("bad.png", code, StringComparison.Ordinal);
    }

    [Fact]
    public void The_code_names_a_measured_size_for_fit_to_image_and_stretches_for_fill()
    {
        string measured = ImagesToPdfCode.Build([Wide()], new ImagesToPdfOptions { PageSize = ImagesPageSize.FitToImage, MarginMillimetres = 0 });
        string fill = ImagesToPdfCode.Build([Png()], new ImagesToPdfOptions { Fit = ImagesFit.Fill });

        Assert.Contains("page.Size(300f, 150f);", measured, StringComparison.Ordinal);
        Assert.Contains("FitUnproportionally()", fill, StringComparison.Ordinal);
    }

    private sealed class SizeComparer : IEqualityComparer<(double Width, double Height)>
    {
        public bool Equals((double Width, double Height) x, (double Width, double Height) y) =>
            Math.Abs(x.Width - y.Width) < 0.02 && Math.Abs(x.Height - y.Height) < 0.02;

        public int GetHashCode((double Width, double Height) obj) => 0;
    }
}
