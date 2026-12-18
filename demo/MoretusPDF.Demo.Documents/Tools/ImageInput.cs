using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>An image or SVG file to put on a page. Read once, on first use; the result (or the reason it failed) is kept.</summary>
public sealed class ImageInput
{
    // 96 pixels to the inch, 72 points to the inch.
    private const float PointsPerPixel = 0.75f;
    private readonly Lazy<Decoded> _decoded;

    public ImageInput(string fileName, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(data);
        FileName = fileName;
        Data = data;
        _decoded = new Lazy<Decoded>(Decode);
    }

    /// <summary>The file name, used in reports.</summary>
    public string FileName { get; }

    /// <summary>The file's bytes.</summary>
    public byte[] Data { get; }

    /// <summary>Why the file cannot be used (corrupt, unsupported, or an SVG feature that is not drawn), or null when it can.</summary>
    public string? Problem => _decoded.Value.Problem;

    /// <summary>True for an SVG, which is drawn as vectors; false for a PNG or JPEG.</summary>
    public bool IsSvg => _decoded.Value.IsSvg;

    /// <summary>Natural width in points (the file's pixels at 96 dpi). Zero when <see cref="Problem"/> is set.</summary>
    public float WidthPoints => _decoded.Value.Width;

    /// <summary>Natural height in points (the file's pixels at 96 dpi). Zero when <see cref="Problem"/> is set.</summary>
    public float HeightPoints => _decoded.Value.Height;

    internal Image? Raster => _decoded.Value.Raster;

    internal SvgImage? Svg => _decoded.Value.Svg;

    private sealed record Decoded(bool IsSvg, float Width, float Height, Image? Raster, SvgImage? Svg, string? Problem);

    private Decoded Decode()
    {
        bool svg = IsSvgFile(FileName, Data);
        try
        {
            if (Data.Length == 0)
            {
                return Failed(svg, "The file is empty.");
            }

            if (svg)
            {
                string text = System.Text.Encoding.UTF8.GetString(Data).TrimStart('﻿');
                SvgImage image = SvgImage.FromText(text);
                (float width, float height) = SvgSize(text);
                return new Decoded(true, width, height, null, image, null);
            }

            Image raster = Image.FromBinaryData(Data);
            return new Decoded(false, raster.Width * PointsPerPixel, raster.Height * PointsPerPixel, raster, null, null);
        }
#pragma warning disable CA1031 // Whatever a decoder throws on a hostile file is that file's reason, never a crash of the page.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            return Failed(svg, Reason(exception));
        }
    }

    private static Decoded Failed(bool svg, string reason) => new(svg, 0, 0, null, null, reason);

    // "InvalidDataException: The page tree..." style prefixes mean nothing to a reader; the message is enough.
    private static string Reason(Exception exception) => string.IsNullOrWhiteSpace(exception.Message) ? "The file is not a usable image." : exception.Message;

    private static bool IsSvgFile(string fileName, byte[] data)
    {
        if (fileName.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // A PNG or JPEG starts with a signature byte that is never '<'; an SVG starts with markup.
        int index = 0;
        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
        {
            index = 3;
        }

        while (index < data.Length && data[index] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
        {
            index++;
        }

        return index < data.Length && data[index] == (byte)'<';
    }

    // The size SvgParser draws at, which the library does not expose: width and height of the root (or the view box
    // when one is missing), in CSS pixels, then points.
    private static (float Width, float Height) SvgSize(string text)
    {
        XmlReaderSettings settings = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
        using StringReader reader = new(text);
        using XmlReader xml = XmlReader.Create(reader, settings);
        XElement root = XDocument.Load(xml).Root ?? throw new InvalidDataException("The SVG has no root element.");
        double[]? box = root.Attribute("viewBox")?.Value
            .Split([' ', ',', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(part => double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : double.NaN)
            .ToArray();
        double? viewWidth = box is { Length: 4 } && box[2] > 0 ? box[2] : null;
        double? viewHeight = box is { Length: 4 } && box[3] > 0 ? box[3] : null;
        double? width = Length(root.Attribute("width")?.Value) ?? viewWidth;
        double? height = Length(root.Attribute("height")?.Value) ?? viewHeight;
        if (width is null && height is null)
        {
            throw new InvalidDataException("The SVG has no size: give its root element a viewBox, or a width and a height.");
        }

        double ratio = viewWidth is double vw && viewHeight is double vh ? vh / vw : 1;
        width ??= height!.Value / ratio;
        height ??= width.Value * ratio;
        return ((float)(width.Value * PointsPerPixel), (float)(height.Value * PointsPerPixel));
    }

    private static double? Length(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        string text = value.Trim();
        int end = text.Length;
        while (end > 0 && char.IsLetter(text[end - 1]))
        {
            end--;
        }

        if (text.EndsWith('%') || !double.TryParse(text[..end], NumberStyles.Float, CultureInfo.InvariantCulture, out double number) || !(number > 0) || number > 1e7)
        {
            return null;
        }

        return text[end..].ToLowerInvariant() switch
        {
            "pt" => number / PointsPerPixel,
            "mm" => number * 96 / 25.4,
            "cm" => number * 96 / 2.54,
            "in" => number * 96,
            "pc" => number * 16,
            _ => number,
        };
    }
}
