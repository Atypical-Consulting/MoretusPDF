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
    private ImageData(int width, int height, string colorSpace, int bitsPerComponent, byte[] data, bool isJpeg, string? decode, ImageData? softMask)
    {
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

        throw new NotSupportedException($"Unsupported image format{Describe(data)}: only PNG and JPEG images are supported.");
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

            if (marker is 0xD9 or 0xDA)
            {
                break;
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
            if (marker == 0xEE && segment.StartsWith("Adobe"u8))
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
        return new ImageData(width, height, colorSpace, 8, [.. jpeg], isJpeg: true, decode, softMask: null);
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
        string format =
            data.StartsWith("GIF8"u8) ? "GIF" :
            data.StartsWith("RIFF"u8) && data.Length >= 12 && data[8..12].SequenceEqual("WEBP"u8) ? "WebP" :
            data.StartsWith("BM"u8) ? "BMP" :
            data.StartsWith("II*\0"u8) || data.StartsWith("MM\0*"u8) ? "TIFF" :
            data.Length >= 12 && data[4..8].SequenceEqual("ftyp"u8) ? "AVIF/HEIF" :
            data.StartsWith("<svg"u8) || data.StartsWith("<?xml"u8) ? "SVG" :
            data.StartsWith("%PDF"u8) ? "PDF" :
            string.Empty;
        return format.Length == 0 ? string.Empty : $" ({format})";
    }

    public int Write(PdfWriter writer)
    {
        string smask = SoftMask is null ? string.Empty : string.Create(CultureInfo.InvariantCulture, $" /SMask {SoftMask.Write(writer)} 0 R");
        string dictionary = Dictionary() + smask;
        return IsJpeg
            ? writer.AddStream(dictionary + " /Filter /DCTDecode", Data, compress: false)
            : writer.AddStream(dictionary, Data);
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
