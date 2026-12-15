using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;

namespace MoretusPDF.Tests;

public sealed class ImagesSharedTests
{
    private static readonly DocumentMetadata Metadata = new() { Title = "Images", TimeProvider = new FixedClock(new DateTimeOffset(2026, 12, 15, 10, 0, 0, TimeSpan.Zero)) };

    [Fact]
    public void A_shared_image_used_on_every_page_is_written_once()
    {
        Image logo = Image.FromFile(Assets.Path("Images/logo-rgba.png"));
        Image photo = Image.FromFile(Assets.Path("Images/jpeg-rgb-progressive.jpg"));

        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A5);
            page.Margin(20);
            page.Header().Height(30).Image(logo).FitArea();
            page.Content().Column(column =>
            {
                foreach (int i in Enumerable.Range(0, 60))
                {
                    column.Item().Row(row =>
                    {
                        row.ConstantItem(40).Image(photo);
                        row.ConstantItem(20).Image(logo);
                        row.RelativeItem().Text($"Ligne {i}");
                    });
                }
            });
        })).WithMetadata(Metadata).GeneratePdf();
        Assets.Save("images-shared.pdf", pdf);

        using PdfDocument document = PdfDocument.Open(pdf);
        Assert.True(document.NumberOfPages > 2);
        int placements = document.GetPages().Sum(p => p.GetImages().Count());
        Assert.Equal(document.NumberOfPages + 120, placements);

        // logo (image + soft mask) and photo: three objects, however many times they are drawn.
        Assert.Equal(3, RawPdf.ImageObjects(pdf));
    }

    [Fact]
    public void Identical_content_loaded_separately_is_written_once_and_different_content_is_not()
    {
        byte[] png = Assets.Read("Images/png-rgb-8.png");
        byte[] jpeg = Assets.Read("Images/jpeg-gray.jpg");

        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(400, 400);
            page.Content().Column(column =>
            {
                column.Item().Width(30).Image(png);
                column.Item().Width(30).Image([.. png]);
                column.Item().Width(30).Image(Image.FromBinaryData(png));
                column.Item().Width(30).Image(Assets.Path("Images/png-rgb-8-adam7.png"));
                column.Item().Width(30).Image(jpeg);
                column.Item().Width(30).Image(Image.FromStream(new MemoryStream(jpeg)));
                column.Item().Width(30).Image(Assets.Read("Images/png-gray-8.png"));
            });
        })).GeneratePdf();
        Assets.Save("images-dedup.pdf", pdf);

        using PdfDocument document = PdfDocument.Open(pdf);
        Assert.Equal(7, document.GetPage(1).GetImages().Count());
        Assert.Equal(3, RawPdf.ImageObjects(pdf));
    }

    [Fact]
    public void Output_is_deterministic_and_independent_of_threads_sharing_one_image()
    {
        Image logo = Image.FromFile(Assets.Path("Images/logo-rgba.png"));
        Image cmyk = Image.FromFile(Assets.Path("Images/jpeg-cmyk-adobe.jpg"));
        byte[] Generate() => Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A5);
            page.Content().Column(column =>
            {
                column.Item().Background("#8000FF00").Padding(5).Image(logo);
                column.Item().Width(100).Image(cmyk);
                column.Item().Text("transparent").FontColor("#40FF0000");
            });
        })).WithMetadata(Metadata).GeneratePdf();

        byte[] reference = Generate();
        byte[][] parallel = new byte[16][];
        Parallel.For(0, parallel.Length, i => parallel[i] = Generate());
        Assert.All(parallel, pdf => Assert.Equal(reference, pdf));
        Assets.Save("images-deterministic.pdf", reference);
    }

    [Fact]
    public void Image_reports_its_pixel_size_and_rejects_null()
    {
        Image image = Image.FromFile(Assets.Path("Images/jpeg-rgb-baseline.jpg"));
        Assert.Equal((48, 32), (image.Width, image.Height));
        Assert.Throws<ArgumentNullException>(() => Image.FromBinaryData(null!));
        Assert.Throws<ArgumentNullException>(() => Image.FromStream(null!));
        Assert.Throws<ArgumentNullException>(() => Document.Create(c => c.Page(p => p.Content().Image((Image)null!))).GeneratePdf());
    }

    [Fact]
    public void A_seekable_stream_survives_both_layout_passes_and_is_rewound()
    {
        using MemoryStream stream = new([.. new byte[5], .. Assets.Read("Images/png-rgba-8.png")]);
        stream.Position = 5;
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Content().Column(column =>
            {
                column.Item().Width(40).Image(stream);
                column.Item().Text(text =>
                {
                    text.CurrentPageNumber();
                    text.Span("/");
                    text.TotalPages();
                });
            });
        })).GeneratePdf();

        Assert.Equal(5, stream.Position);
        using PdfDocument document = PdfDocument.Open(pdf);
        Assert.Single(document.GetPage(1).GetImages());
    }
}
