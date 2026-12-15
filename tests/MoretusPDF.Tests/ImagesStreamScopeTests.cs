using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace MoretusPDF.Tests;

/// <summary>Forward-only streams across layout passes, buffer ownership and the short #ARGB colour form.</summary>
public sealed class ImagesStreamScopeTests
{
    [Fact]
    public void Forward_only_streams_are_read_once_and_replayed_in_call_order_on_every_page()
    {
        byte[] gray = Assets.Read("Images/jpeg-gray.jpg");
        byte[] rgb = Assets.Read("Images/jpeg-rgb-baseline.jpg");
        int reads = 0;

        byte[] Generate()
        {
            using OneShotStream first = new(gray, () => reads++);
            using OneShotStream second = new(rgb, () => reads++);
            return Document.Create(container => container.Page(page =>
            {
                page.Size(200, 200);
                page.Content().Column(column =>
                {
                    column.Item().Width(40).Image(first);
                    column.Item().Width(40).Image(second);

                    // A document generated inside Compose has its own scope and leaves the outer one intact.
                    byte[] inner = Document.Create(c => c.Page(p => p.Content().Image(new OneShotStream(rgb, () => { })))).GeneratePdf();
                    column.Item().Text(inner.Length > 0 ? "inner ok" : "inner empty");
                    column.Item().Text(text => text.TotalPages());
                });
            })).GeneratePdf();
        }

        byte[] pdf = Generate();
        Assets.Save("images-stream-scope-forward-only.pdf", pdf);

        // Two streams, each read exactly once although the document was composed for two passes.
        Assert.Equal(2, reads);
        Assert.Equal(pdf, Generate());
        using PdfDocument document = PdfDocument.Open(pdf);
        Page page = document.GetPage(1);
        Assert.Equal([gray, rgb], page.GetImages().OrderByDescending(i => i.BoundingBox.Top).Select(i => i.RawMemory.ToArray()));
        Assert.Contains("inner ok", page.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Shared_images_do_not_depend_on_the_source_buffer_and_still_deduplicate()
    {
        byte[] buffer = Assets.Read("Images/jpeg-rgb-baseline.jpg");
        byte[] original = [.. buffer];
        Image first = Image.FromBinaryData(buffer);
        buffer.AsSpan().Fill(0xAB);
        Image second = Image.FromBinaryData(original);

        byte[] pdf = Document.Create(container => container.Page(page =>
        {
            page.Size(200, 200);
            page.Content().Column(column =>
            {
                column.Item().Width(40).Image(first);
                column.Item().Width(40).Image(second);
            });
        })).GeneratePdf();
        Assets.Save("images-stream-scope-buffer.pdf", pdf);

        using PdfDocument document = PdfDocument.Open(pdf);
        IPdfImage[] images = [.. document.GetPage(1).GetImages()];
        Assert.Equal(2, images.Length);
        Assert.All(images, image => Assert.Equal(original, image.RawMemory.ToArray()));
        // Same content hash: one XObject serves both placements.
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Count(System.Text.Encoding.Latin1.GetString(pdf), "/DCTDecode"));
    }

    [Theory]
    [InlineData("#8F00", "#88FF0000")]
    [InlineData("#F0A5", "#FF00AA55")]
    [InlineData("#0123", "#00112233")]
    public void Short_ARGB_matches_its_long_form(string shortForm, string longForm)
    {
        ArgumentNullException.ThrowIfNull(shortForm);
        static byte[] Paint(string color) => Document.Create(container => container.Page(page =>
        {
            page.Size(100, 100);
            page.Content().Height(40).Background(color);
        })).GeneratePdf();

        byte[] pdf = Paint(shortForm);
        Assets.Save($"images-stream-scope-argb-{shortForm.TrimStart('#')}.pdf", pdf);
        Assert.Equal(Paint(longForm), pdf);
    }

    [Theory]
    [InlineData("#12")]
    [InlineData("#12345")]
    [InlineData("#1234567")]
    [InlineData("#GGGG")]
    public void Malformed_colours_are_rejected(string color) =>
        Assert.Throws<ArgumentException>(() => Document.Create(c => c.Page(p => p.Content().Background(color))).GeneratePdf());

    /// <summary>A forward-only stream that reports when it is read to the end.</summary>
    private sealed class OneShotStream(byte[] data, Action readToEnd) : Stream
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

        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = inner.Read(buffer, offset, count);
            if (read == 0 && count > 0)
            {
                readToEnd();
            }

            return read;
        }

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
