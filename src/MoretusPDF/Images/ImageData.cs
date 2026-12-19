using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using MoretusPDF.Pdf;

namespace MoretusPDF.Images;

/// <summary>
/// An image ready to be written as a PDF image XObject: either decoded samples (PNG, Flate-compressed
/// when written) or a JPEG file passed through unchanged with /DCTDecode. Immutable once built, so one
/// instance can be shared by any number of documents and threads.
/// </summary>
internal sealed class ImageData
{
    private ImageData(int width, int height, string colorSpace, int bitsPerComponent, byte[] data, bool isJpeg, string? decode, ImageData? softMask, int orientation = 1)
    {
        Orientation = orientation;
        Width = width;
        Height = height;
        ColorSpace = colorSpace;
        BitsPerComponent = bitsPerComponent;
        Data = data;
        IsJpeg = isJpeg;
        Decode = decode;
        SoftMask = softMask;
        ContentHash = ComputeHash();
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>EXIF orientation (1 to 8), applied when the image is drawn; 1 means as stored.</summary>
    public int Orientation { get; }

    /// <summary>True when the EXIF orientation swaps width and height (orientations 5 to 8).</summary>
    public bool IsTransposed => Orientation >= 5;

    /// <summary>Width as displayed, after the EXIF orientation.</summary>
    public int DisplayWidth => IsTransposed ? Height : Width;

    /// <summary>Height as displayed, after the EXIF orientation.</summary>
    public int DisplayHeight => IsTransposed ? Width : Height;

    /// <summary>PDF colour space name: /DeviceGray, /DeviceRGB or /DeviceCMYK.</summary>
    public string ColorSpace { get; }

    public int BitsPerComponent { get; }

    /// <summary>Uncompressed samples (big-endian when 16-bit), or the whole JPEG file.</summary>
    public byte[] Data { get; }

    public bool IsJpeg { get; }

    /// <summary>Content of the /Decode array, when the samples must be inverted.</summary>
    public string? Decode { get; }

    /// <summary>Alpha channel, written as the /SMask of the image.</summary>
    public ImageData? SoftMask { get; }

    /// <summary>SHA-256 of everything written for this image: equal hashes mean one XObject can serve both.</summary>
    public string ContentHash { get; }

    /// <summary>Decodes PNG or JPEG data, detected by its signature whatever the file name says.</summary>
    public static ImageData FromBytes(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.AsSpan().StartsWith(PngDecoder.Signature))
        {
            return PngDecoder.Decode(data);
        }

        if (data.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
        {
            return FromJpeg(data);
        }

        string format = Describe(data);
        string hint = format == " (SVG)" ? " Draw SVG as vectors with Svg(...) instead." : string.Empty;
        throw new NotSupportedException($"Unsupported image format{format}: only PNG and JPEG images are supported.{hint}");
    }

    internal static ImageData Raster(int width, int height, int components, int bitsPerComponent, byte[] samples, byte[]? alpha)
    {
        ImageData? mask = alpha is null ? null : new ImageData(width, height, "/DeviceGray", bitsPerComponent, alpha, isJpeg: false, decode: null, softMask: null);
        return new ImageData(width, height, components == 1 ? "/DeviceGray" : "/DeviceRGB", bitsPerComponent, samples, isJpeg: false, decode: null, mask);
    }

    /// <summary>
    /// Reads the frame header of a JPEG file (baseline or progressive, 8-bit, gray/RGB/CMYK). The file
    /// itself is embedded unchanged: PDF viewers decode DCT data natively.
    /// </summary>
    public static ImageData FromJpeg(byte[] jpeg)
    {
        ArgumentNullException.ThrowIfNull(jpeg);
        int position = 2;
        bool adobe = false;
        int orientation = 1;
        (int Width, int Height, int Components)? frame = null;
        while (true)
        {
            if (position >= jpeg.Length || jpeg[position] != 0xFF)
            {
                throw new InvalidDataException($"Invalid JPEG: marker expected at offset {position}.");
            }

            while (position < jpeg.Length && jpeg[position] == 0xFF)
            {
                position++;
            }

            if (position >= jpeg.Length)
            {
                throw new InvalidDataException("Invalid JPEG: the file is truncated.");
            }

            byte marker = jpeg[position++];
            if (marker is 0x01 or (>= 0xD0 and <= 0xD7))
            {
                continue;
            }

            if (marker == 0xD9)
            {
                throw new InvalidDataException("Invalid JPEG: the file ends (EOI) before any image data (SOS).");
            }

            if (marker == 0xF7)
            {
                throw new NotSupportedException("Unsupported JPEG encoding (JPEG-LS, SOF55): only baseline and progressive Huffman JPEGs can be embedded.");
            }

            if (position + 2 > jpeg.Length)
            {
                throw new InvalidDataException("Invalid JPEG: the file is truncated.");
            }

            int length = BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(position));
            if (length < 2 || position + length > jpeg.Length)
            {
                throw new InvalidDataException($"Invalid JPEG: segment 0x{marker:X2} at offset {position} is truncated.");
            }

            ReadOnlySpan<byte> segment = jpeg.AsSpan(position + 2, length - 2);
            if (marker == 0xDA)
            {
                // Start of scan: the header lists Ns components (1 to 4), then the compressed data follows.
                if (segment.Length < 1 || segment[0] is < 1 or > 4 || segment.Length != 4 + (2 * segment[0]))
                {
                    throw new InvalidDataException($"Invalid JPEG: scan header at offset {position} is malformed.");
                }

                if (position + length >= jpeg.Length)
                {
                    throw new InvalidDataException("Invalid JPEG: the file is truncated before the image data.");
                }

                break;
            }

            if (marker == 0xE1 && orientation == 1)
            {
                orientation = ExifOrientation(segment);
            }
            else if (marker == 0xEE && segment.StartsWith("Adobe"u8))
            {
                adobe = true;
            }
            else if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
            {
                frame = ReadFrame(marker, segment);
            }

            position += length;
        }

        if (frame is not (int width, int height, int components))
        {
            throw new InvalidDataException("Invalid JPEG: no frame header (SOF) before the image data.");
        }

        string colorSpace = components switch { 1 => "/DeviceGray", 3 => "/DeviceRGB", _ => "/DeviceCMYK" };

        // Adobe (Photoshop) CMYK JPEGs store inverted values; the APP14 marker is how readers know.
        string? decode = components == 4 && adobe ? "1 0 1 0 1 0 1 0" : null;
        // Copied: the caller may reuse its buffer, and the image must stay what was hashed.
        return new ImageData(width, height, colorSpace, 8, [.. jpeg], isJpeg: true, decode, softMask: null, orientation);
    }

    /// <summary>
    /// Orientation tag (0x0112) of the first IFD of an APP1 "Exif" segment, or 1 when absent or
    /// malformed: a broken EXIF block must not make the picture unusable, viewers ignore it too.
    /// </summary>
    internal static int ExifOrientation(ReadOnlySpan<byte> app1)
    {
        if (!app1.StartsWith("Exif\0\0"u8))
        {
            return 1;
        }

        ReadOnlySpan<byte> tiff = app1[6..];
        if (tiff.Length < 8)
        {
            return 1;
        }

        bool little = tiff.StartsWith("II*\0"u8);
        if (!little && !tiff.StartsWith("MM\0*"u8))
        {
            return 1;
        }

        uint ifd = little ? BinaryPrimitives.ReadUInt32LittleEndian(tiff[4..]) : BinaryPrimitives.ReadUInt32BigEndian(tiff[4..]);
        if (ifd > (uint)tiff.Length - 2)
        {
            return 1;
        }

        ReadOnlySpan<byte> entries = tiff[(int)ifd..];
        int count = little ? BinaryPrimitives.ReadUInt16LittleEndian(entries) : BinaryPrimitives.ReadUInt16BigEndian(entries);
        entries = entries[2..];
        for (int i = 0; i < count && entries.Length >= 12; i++, entries = entries[12..])
        {
            int tag = little ? BinaryPrimitives.ReadUInt16LittleEndian(entries) : BinaryPrimitives.ReadUInt16BigEndian(entries);
            int type = little ? BinaryPrimitives.ReadUInt16LittleEndian(entries[2..]) : BinaryPrimitives.ReadUInt16BigEndian(entries[2..]);
            if (tag == 0x0112 && type == 3)
            {
                int value = little ? BinaryPrimitives.ReadUInt16LittleEndian(entries[8..]) : BinaryPrimitives.ReadUInt16BigEndian(entries[8..]);
                return value is >= 1 and <= 8 ? value : 1;
            }
        }

        return 1;
    }

    private static (int Width, int Height, int Components) ReadFrame(byte marker, ReadOnlySpan<byte> segment)
    {
        if (marker is not (0xC0 or 0xC1 or 0xC2))
        {
            throw new NotSupportedException($"Unsupported JPEG encoding (SOF{marker - 0xC0}): only baseline and progressive Huffman JPEGs can be embedded.");
        }

        if (segment.Length < 6)
        {
            throw new InvalidDataException("Invalid JPEG: frame header is truncated.");
        }

        int precision = segment[0];
        int height = BinaryPrimitives.ReadUInt16BigEndian(segment[1..]);
        int width = BinaryPrimitives.ReadUInt16BigEndian(segment[3..]);
        int components = segment[5];
        if (precision != 8)
        {
            throw new NotSupportedException($"Unsupported JPEG precision {precision} bits: only 8-bit JPEGs can be embedded.");
        }

        if (width == 0 || height == 0)
        {
            throw new NotSupportedException("Unsupported JPEG: the image height is defined after the scan (DNL marker) or the width is zero.");
        }

        if (components is not (1 or 3 or 4))
        {
            throw new NotSupportedException($"Unsupported JPEG with {components} colour components: expected 1 (gray), 3 (RGB/YCbCr) or 4 (CMYK).");
        }

        return (width, height, components);
    }

    private static string Describe(ReadOnlySpan<byte> data)
    {
        // SVG text may start with a byte order mark, blank lines, a comment or a DOCTYPE.
        ReadOnlySpan<byte> text = (data.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? data[3..] : data).TrimStart(" \t\r\n"u8);
        string format =
            data.StartsWith("GIF8"u8) ? "GIF" :
            data.StartsWith("RIFF"u8) && data.Length >= 12 && data[8..12].SequenceEqual("WEBP"u8) ? "WebP" :
            data.StartsWith("BM"u8) ? "BMP" :
            data.StartsWith("II*\0"u8) || data.StartsWith("MM\0*"u8) ? "TIFF" :
            data.Length >= 12 && data[4..8].SequenceEqual("ftyp"u8) ? "AVIF/HEIF" :
            text.StartsWith("<svg"u8) || text.StartsWith("<?xml"u8) || (text.StartsWith("<!"u8) && text.IndexOf("<svg"u8) >= 0) ? "SVG" :
            data.StartsWith("%PDF"u8) ? "PDF" :
            string.Empty;
        return format.Length == 0 ? string.Empty : $" ({format})";
    }

    /// <summary>Writes the image XObject; <paramref name="written"/> maps content hashes to objects already written, so identical soft masks are shared.</summary>
    public int Write(IPdfObjectSink writer, Dictionary<string, int> written)
    {
        if (written.TryGetValue(ContentHash, out int existing))
        {
            return existing;
        }

        string smask = SoftMask is null ? string.Empty : string.Create(CultureInfo.InvariantCulture, $" /SMask {SoftMask.Write(writer, written)} 0 R");
        string dictionary = Dictionary() + smask;
        int id = IsJpeg
            ? writer.AddStream(dictionary + " /Filter /DCTDecode", Data, compress: false)
            : writer.AddStream(dictionary, Data);
        written.Add(ContentHash, id);
        return id;
    }

    private string Dictionary()
    {
        string decode = Decode is null ? string.Empty : $" /Decode [{Decode}]";
        return string.Create(CultureInfo.InvariantCulture, $" /Type /XObject /Subtype /Image /Width {Width} /Height {Height} /ColorSpace {ColorSpace} /BitsPerComponent {BitsPerComponent}{decode}");
    }

    private string ComputeHash()
    {
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encoding.ASCII.GetBytes(Dictionary() + (IsJpeg ? " DCT " : " RAW ") + (SoftMask?.ContentHash ?? "-") + " "));
        hash.AppendData(Data);
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
