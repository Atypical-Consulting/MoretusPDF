using System.Security.Cryptography;
using System.Text;
using MoretusPDF.Drawing;
using MoretusPDF.Fonts;

namespace MoretusPDF.Svg;

/// <summary>
/// A parsed SVG document, ready to be written once per PDF as a Form XObject. The content stream
/// draws in a space of <see cref="Width"/> x <see cref="Height"/> points with the origin at the
/// bottom-left corner, which is also the form's bounding box.
/// </summary>
internal sealed class SvgDrawing
{
    public SvgDrawing(float width, float height, byte[] content, IReadOnlyList<SvgAlpha> alphas, IReadOnlyList<SvgForm> forms, IReadOnlyList<string> invoked, IReadOnlyList<SvgPattern> patterns, IReadOnlyList<OpenTypeFont> fonts, IReadOnlyList<SvgGlyphRun> runs)
    {
        Width = width;
        Height = height;
        Content = content;
        Alphas = alphas;
        Forms = forms;
        Invoked = invoked;
        Patterns = patterns;
        Fonts = fonts;
        Runs = runs;

        // Identical drawings loaded separately share one XObject: the hash covers everything written.
        using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(BitConverter.GetBytes(width));
        hash.AppendData(BitConverter.GetBytes(height));
        foreach (SvgAlpha alpha in alphas)
        {
            hash.AppendData(BitConverter.GetBytes(alpha.Fill));
            hash.AppendData(BitConverter.GetBytes(alpha.Stroke));
            if (alpha.Mask is string mask)
            {
                hash.AppendData(Encoding.ASCII.GetBytes(mask));
            }
        }

        foreach (SvgForm form in forms)
        {
            hash.AppendData(Encoding.ASCII.GetBytes(form.Luminosity ? form.Name + "L" : form.Name));
            foreach (double edge in (double[])[form.Left, form.Bottom, form.Right, form.Top])
            {
                hash.AppendData(BitConverter.GetBytes(edge));
            }

            hash.AppendData(BitConverter.GetBytes(form.Content.Length));
            hash.AppendData(form.Content);
        }

        foreach (SvgPattern pattern in patterns)
        {
            hash.AppendData(Encoding.ASCII.GetBytes(pattern.Name + pattern.Dictionary));
            hash.AppendData(BitConverter.GetBytes(pattern.Content?.Length ?? -1));
            hash.AppendData(pattern.Content ?? []);
        }

        // Text: each font by its name and size, and each run by its font and glyphs.
        foreach (OpenTypeFont font in fonts)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(font.PostScriptName + "\n" + font.FamilyName + "\n"));
            hash.AppendData(BitConverter.GetBytes(font.GlyphCount));
            hash.AppendData(BitConverter.GetBytes(font.Weight));
        }

        foreach (SvgGlyphRun run in runs)
        {
            hash.AppendData(BitConverter.GetBytes(run.Font));
            hash.AppendData(BitConverter.GetBytes(run.Glyphs.Length));
            foreach (ShapedGlyph glyph in run.Glyphs)
            {
                hash.AppendData(BitConverter.GetBytes(glyph.Id));
                hash.AppendData(BitConverter.GetBytes(glyph.CodePoint));
                hash.AppendData(BitConverter.GetBytes(glyph.Kern));
            }
        }

        hash.AppendData(content);
        Hash = Convert.ToHexString(hash.GetHashAndReset());
    }

    /// <summary>The fonts the text of the drawing shows, named T1, T2, ... in the content, in that order.</summary>
    public IReadOnlyList<OpenTypeFont> Fonts { get; }

    /// <summary>
    /// The glyph runs of the drawing's text. Glyph codes depend on the document the drawing is shown
    /// in, so each content stream holds the marker <see cref="RunMarker"/>, the run's index and the
    /// marker again where a run's TJ array goes; <see cref="Show"/> writes the arrays in.
    /// </summary>
    public IReadOnlyList<SvgGlyphRun> Runs { get; }

    /// <summary>The byte that brackets the index of a glyph run in a content stream until it is shown.</summary>
    public const byte RunMarker = 1;

    /// <summary>
    /// The drawing with the TJ array of every run (<paramref name="arrays"/>, by run index) written
    /// in place of its marker, in the content and in every nested form and pattern tile.
    /// </summary>
    public SvgDrawing Show(IReadOnlyList<string> arrays)
    {
        byte[] Fill(byte[] content)
        {
            if (Array.IndexOf(content, RunMarker) < 0)
            {
                return content;
            }

            List<byte> shown = new(content.Length);
            int at = 0;
            while (at < content.Length)
            {
                int start = Array.IndexOf(content, RunMarker, at);
                if (start < 0)
                {
                    shown.AddRange(content.AsSpan(at));
                    break;
                }

                int end = Array.IndexOf(content, RunMarker, start + 1);
                shown.AddRange(content.AsSpan(at, start - at));
                int run = int.Parse(Encoding.ASCII.GetString(content, start + 1, end - start - 1), System.Globalization.CultureInfo.InvariantCulture);
                shown.AddRange(Encoding.ASCII.GetBytes(arrays[run]));
                at = end + 1;
            }

            return [.. shown];
        }

        return new SvgDrawing(
            Width,
            Height,
            Fill(Content),
            Alphas,
            [.. Forms.Select(form => form with { Content = Fill(form.Content) })],
            Invoked,
            [.. Patterns.Select(pattern => pattern.Content is byte[] tile ? pattern with { Content = Fill(tile) } : pattern)],
            Fonts,
            []);
    }

    /// <summary>The patterns (gradients and tiles) the content and nested forms paint with, in name order.</summary>
    public IReadOnlyList<SvgPattern> Patterns { get; }

    /// <summary>Intrinsic width in points.</summary>
    public float Width { get; }

    /// <summary>Intrinsic height in points.</summary>
    public float Height { get; }

    /// <summary>The uncompressed content stream.</summary>
    public byte[] Content { get; }

    /// <summary>The graphics states the content selects with gs, in name order.</summary>
    public IReadOnlyList<SvgAlpha> Alphas { get; }

    /// <summary>SHA-256 of the size, graphics states, nested forms and content.</summary>
    public string Hash { get; }

    /// <summary>The nested forms (transparency groups and soft masks), inner ones first, so each is written after the forms it uses.</summary>
    public IReadOnlyList<SvgForm> Forms { get; }

    /// <summary>The names of the transparency groups the content paints with Do.</summary>
    public IReadOnlyList<string> Invoked { get; }
}

/// <summary>
/// A fill and stroke opacity pair (0 to 1), written as an ExtGState named <see cref="Name"/> in the
/// form's own resources; with a <see cref="Mask"/>, the state also sets that soft mask form.
/// </summary>
internal readonly record struct SvgAlpha(string Name, double Fill, double Stroke, string? Mask = null);

/// <summary>
/// A form nested in an SVG drawing: a transparency group painted with Do (it invokes the groups
/// named in <see cref="Forms"/>), or, when <see cref="IsMask"/>, a soft mask: the alpha mask of a
/// clipPath, or, when <see cref="Luminosity"/>, the luminosity mask of a gradient's opacities.
/// Its bounding box is in the user space where it is painted.
/// </summary>
internal sealed record SvgForm(string Name, bool IsMask, double Left, double Bottom, double Right, double Top, byte[] Content, IReadOnlyList<string> Forms, bool Luminosity = false);
