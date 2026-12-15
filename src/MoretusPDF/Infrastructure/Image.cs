using MoretusPDF.Images;

namespace MoretusPDF.Infrastructure;

/// <summary>
/// A PNG or JPEG image decoded once and reusable in any number of containers and documents, for
/// example a logo repeated on every page: <c>container.Image(logo)</c>. Within one PDF, identical
/// image content is written only once. Instances are immutable and safe to share between threads.
/// </summary>
public sealed class Image
{
    private Image(ImageData data) => Data = data;

    /// <summary>Width of the image as displayed, in pixels (after the JPEG EXIF orientation).</summary>
    public int Width => Data.DisplayWidth;

    /// <summary>Height of the image as displayed, in pixels (after the JPEG EXIF orientation).</summary>
    public int Height => Data.DisplayHeight;

    internal ImageData Data { get; }

    /// <summary>Loads a PNG or JPEG image from its bytes; the format is detected from the content.</summary>
    /// <exception cref="NotSupportedException">The data is not a PNG or JPEG image, or uses an unsupported variant.</exception>
    /// <exception cref="InvalidDataException">The image is damaged.</exception>
    public static Image FromBinaryData(byte[] imageData) => new(ImageData.FromBytes(imageData));

    /// <summary>Loads a PNG or JPEG image from a file.</summary>
    public static Image FromFile(string filePath) => FromBinaryData(File.ReadAllBytes(filePath));

    /// <summary>Loads a PNG or JPEG image from a stream, read from its current position to the end. The stream is not disposed.</summary>
    public static Image FromStream(Stream fileStream)
    {
        ArgumentNullException.ThrowIfNull(fileStream);
        using MemoryStream buffer = new();
        fileStream.CopyTo(buffer);
        return FromBinaryData(buffer.ToArray());
    }
}
