using System.Globalization;
using System.Security.Cryptography;

namespace MoretusPDF.Svg;

/// <summary>
/// A parsed SVG document, ready to be written once per PDF as a Form XObject. The content stream
/// draws in a space of <see cref="Width"/> x <see cref="Height"/> points with the origin at the
/// bottom-left corner, which is also the form's bounding box.
/// </summary>
internal sealed class SvgDrawing
{
    public SvgDrawing(float width, float height, byte[] content, IReadOnlyList<SvgAlpha> alphas)
    {
        Width = width;
        Height = height;
        Content = content;
        Alphas = alphas;

        // Identical drawings loaded separately share one XObject: the hash covers everything written.
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(BitConverter.GetBytes(width));
        hash.AppendData(BitConverter.GetBytes(height));
        foreach (SvgAlpha alpha in alphas)
        {
            hash.AppendData([alpha.Fill, alpha.Stroke]);
        }

        hash.AppendData(content);
        Hash = Convert.ToHexString(hash.GetHashAndReset());
    }

    /// <summary>Intrinsic width in points.</summary>
    public float Width { get; }

    /// <summary>Intrinsic height in points.</summary>
    public float Height { get; }

    /// <summary>The uncompressed content stream.</summary>
    public byte[] Content { get; }

    /// <summary>The graphics states the content selects with gs, in name order.</summary>
    public IReadOnlyList<SvgAlpha> Alphas { get; }

    /// <summary>SHA-256 of the size, graphics states and content.</summary>
    public string Hash { get; }
}

/// <summary>A fill and stroke opacity pair, written as an ExtGState in the form's own resources.</summary>
internal readonly record struct SvgAlpha(byte Fill, byte Stroke)
{
    public string Name => string.Create(CultureInfo.InvariantCulture, $"Gs{Fill:X2}{Stroke:X2}");
}
