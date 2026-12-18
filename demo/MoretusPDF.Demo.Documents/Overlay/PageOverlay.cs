using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;
using MoretusPDF.Operations;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;

namespace MoretusPDF.Demo.Documents.Overlay;

/// <summary>The size of a page as a viewer shows it, in points: its crop box, turned by its rotation.</summary>
/// <param name="Width">Width in points.</param>
/// <param name="Height">Height in points.</param>
public readonly record struct PageDimensions(float Width, float Height);

/// <summary>
/// Draws something over every page of an existing PDF: the engine of the stamp tools (page numbers, watermark,
/// signature). Each page of the source is rebuilt at its displayed size, with the original page drawn unchanged as
/// vector graphics (<see cref="ElementExtensions.PdfPage"/>) on the primary layer and the caller's overlay on a
/// layer above it.
/// </summary>
/// <remarks>
/// <para>The pages are redrawn, not edited: their text, vectors and images are kept, while links, annotations, form
/// fields and bookmarks of the source are not carried over. A tool built on this should say so.</para>
/// <para>Page sizes are read with PdfPig, which the Studio loads on demand: call this only from a tool whose
/// catalog entry sets <c>NeedsPdfReader</c>.</para>
/// <para>Deterministic: the same PDF and the same overlay give the same bytes.</para>
/// </remarks>
public static class PageOverlay
{
    /// <summary>
    /// Returns a copy of <paramref name="pdf"/> with <paramref name="overlay"/> drawn over every page. The output has
    /// the same page count and page sizes as the source (a rotated page comes out upright, at its displayed size).
    /// </summary>
    /// <param name="pdf">The source PDF.</param>
    /// <param name="overlay">
    /// Draws on one page: called with the page's full-size container, its 1-based page number and the total number
    /// of pages. The container spans the whole page, without margin; place the content with alignment and padding.
    /// </param>
    /// <param name="metadata">The output's metadata (title, author...); none when null.</param>
    /// <exception cref="InvalidDataException">The bytes are not a readable PDF, or it has no page.</exception>
    public static byte[] Apply(byte[] pdf, Action<IContainer, int, int> overlay, DocumentMetadata? metadata = null)
    {
        ArgumentNullException.ThrowIfNull(pdf);
        ArgumentNullException.ThrowIfNull(overlay);

        IReadOnlyList<PageDimensions> pages = Measure(pdf);
        Exception? overlayFailure = null;
        Document document = Document.Create(container =>
        {
            for (int index = 0; index < pages.Count; index++)
            {
                int pageNumber = index + 1;
                PageDimensions size = pages[index];
                container.Page(page =>
                {
                    page.Size(size.Width, size.Height);
                    page.Margin(0);
                    page.Content().Layers(layers =>
                    {
                        layers.PrimaryLayer().PdfPage(pdf, pageNumber);
                        layers.Layer().Element(layer =>
                        {
                            try
                            {
                                overlay(layer, pageNumber, pages.Count);
                            }
                            catch (Exception exception)
                            {
                                overlayFailure = exception;
                                throw;
                            }
                        });
                    });
                });
            }
        });

        try
        {
            return (metadata is null ? document : document.WithMetadata(metadata)).GeneratePdf();
        }
        catch (ArgumentOutOfRangeException exception) when (overlayFailure is null && exception.ParamName == "pageNumber")
        {
            // PdfPig counted more pages than the importer can find: the file is not one this tool can read. A failure
            // of the caller's overlay is left alone.
            throw new InvalidDataException("This file is not a PDF that can be read: its page count is inconsistent.", exception);
        }
    }

    /// <summary>
    /// The displayed size of every page of <paramref name="pdf"/>, in page order: the crop box clipped to the media
    /// box, turned by the page's rotation, as <see cref="ElementExtensions.PdfPage"/> places it.
    /// </summary>
    /// <exception cref="InvalidDataException">The bytes are not a readable PDF, or it has no page.</exception>
    public static IReadOnlyList<PageDimensions> Measure(byte[] pdf)
    {
        ArgumentNullException.ThrowIfNull(pdf);

        // The library's own reader decides, as it does for PdfPage and the merge: it repairs what it can.
        if (!PdfMerger.IsReadable(pdf, out string? reason))
        {
            throw new InvalidDataException($"This file is not a PDF that can be read: {reason}");
        }

        List<PageDimensions> sizes = [];
        try
        {
            using PdfDocument document = PdfDocument.Open(pdf);
            foreach (Page page in document.GetPages())
            {
                PdfRectangle crop = page.CropBox.Bounds;
                PdfRectangle media = page.MediaBox.Bounds;
                double width = Math.Min(crop.Right, media.Right) - Math.Max(crop.Left, media.Left);
                double height = Math.Min(crop.Top, media.Top) - Math.Max(crop.Bottom, media.Bottom);
                bool quarterTurn = page.Rotation.Value % 180 != 0;
                sizes.Add(quarterTurn ? new PageDimensions((float)height, (float)width) : new PageDimensions((float)width, (float)height));
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            throw new InvalidDataException("This file is not a PDF that can be read.", exception);
        }

        return sizes.Count > 0 ? sizes : throw new InvalidDataException("This PDF has no page.");
    }
}
