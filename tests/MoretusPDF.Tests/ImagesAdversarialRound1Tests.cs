using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace MoretusPDF.Tests;

/// <summary>Defects found by the adversarial review of the images and transparency track (round 1).</summary>
public sealed class ImagesAdversarialRound1Tests
{
    /// <summary>
    /// Image is documented as "immutable once built" and "decoded once", but a JPEG keeps a reference
    /// to the caller's array: reusing that buffer (pooled buffers, a reused read buffer) after
    /// FromBinaryData silently changes the embedded picture. QuestPDF decodes eagerly, so its Image
    /// does not depend on the source array afterwards.
    /// </summary>
    [Fact]
    public void Shared_JPEG_image_does_not_change_when_the_source_array_is_reused()
    {
        byte[] buffer = Assets.Read("Images/jpeg-rgb-baseline.jpg");
        byte[] original = [.. buffer];
        Image logo = Image.FromBinaryData(buffer);
        Array.Clear(buffer);

        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(200, 200);
            page.Content().Width(96).Image(logo);
        })).GeneratePdf();
        Assets.Save("images-adversarial-jpeg-buffer-reuse.pdf", pdf);

        using PdfDocument document = PdfDocument.Open(pdf);
        IPdfImage image = Assert.Single(document.GetPage(1).GetImages());
        Assert.Equal(original, image.RawMemory.ToArray());
    }

    /// <summary>
    /// QuestPDF accepts #RGB, #ARGB, #RRGGBB and #AARRGGBB. The short #ARGB form of a partially
    /// transparent colour throws instead of painting with opacity 0x88/255.
    /// </summary>
    [Fact]
    public void Short_ARGB_colour_is_accepted_and_painted_with_partial_opacity()
    {
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(200, 200);
            page.Content().Height(50).Background("#8F00");
        })).GeneratePdf();
        Assets.Save("images-adversarial-short-argb.pdf", pdf);

        Assert.Contains("q /Ga88 gs 1 0 0 rg ", RawPdf.Content(pdf), StringComparison.Ordinal);
    }

    /// <summary>
    /// QuestPDF composes a document once, so container.Image(stream) works with any readable stream.
    /// MoretusPDF once composed once per layout pass: a forward-only stream (HTTP response, GZipStream,
    /// blob download) was empty on the second pass and the document failed with NotSupportedException.
    /// </summary>
    [Fact]
    public void Image_from_a_non_seekable_stream_works_like_QuestPDF()
    {
        byte[] jpeg = Assets.Read("Images/jpeg-gray.jpg");
        using ForwardOnlyStream stream = new(jpeg);

        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(200, 200);
            page.Content().Width(96).Image(stream);
        })).GeneratePdf();
        Assets.Save("images-adversarial-forward-only-stream.pdf", pdf);

        using PdfDocument document = PdfDocument.Open(pdf);
        Assert.Equal(jpeg, Assert.Single(document.GetPage(1).GetImages()).RawMemory.ToArray());
    }

    /// <summary>
    /// The raster helper writes to a fixed path under the shared temp folder and deletes the output
    /// first. `dotnet test` runs net10.0 and net11.0 in parallel processes, which render the same
    /// names at the same time: one run deletes the PNG of the other (observed:
    /// FileNotFoundException '.../MoretusPDF.Tests/raster/jpeg-gray-progressive.png' on net11.0).
    /// This reproduces the same collision inside one process.
    /// </summary>
    [Fact]
    public void Raster_helper_is_safe_when_two_runs_render_the_same_name_concurrently()
    {
        Assert.SkipUnless(Raster.Available, "Rasterization uses the macOS PDF renderer (sips).");
        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(100, 100);
            page.Content().Background("#FF0000");
        })).GeneratePdf();

        Parallel.For(0, 6, _ =>
        {
            RasterImage raster = Raster.Page1(pdf, "adversarial-race");
            Assert.True(raster.Width > 0);
        });
    }

    private sealed class ForwardOnlyStream(byte[] data) : Stream
    {
        private readonly MemoryStream inner = new(data, writable: false);

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
