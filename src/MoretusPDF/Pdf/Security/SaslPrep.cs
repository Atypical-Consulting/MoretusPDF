using System.Buffers;
using System.Globalization;
using System.Text;

namespace MoretusPDF.Pdf.Security;

/// <summary>
/// Password preparation for the AES-256 (R6) security handler (ISO 32000-2 §7.6.4.3.3): SASLprep
/// (RFC 4013) then UTF-8, truncated to 127 bytes. A documented subset of RFC 4013: non-ASCII spaces
/// (RFC 3454 table C.1.2) become U+0020, the "commonly mapped to nothing" characters (B.1) are dropped,
/// the result is normalised to NFKC, and prohibited output (C.2 to C.9) is refused. There is no
/// bidirectional check and no unassigned-code-point check.
/// </summary>
internal static class SaslPrep
{
    private const int MaxBytes = 127;

    /// <summary>
    /// The prepared password bytes. A printable-ASCII password is returned as is (SASLprep is the
    /// identity there).
    /// </summary>
    /// <exception cref="ArgumentException">The password holds a character SASLprep prohibits.</exception>
    /// <exception cref="NotSupportedException">
    /// The password is not ASCII and this runtime has no Unicode normalisation data (globalization-invariant mode).
    /// </exception>
    public static byte[] Prepare(string password) => Prepare(password, static text => text.Normalize(NormalizationForm.FormKC));

    /// <summary><see cref="Prepare(string)"/> with the NFKC normalisation supplied, so tests can model a runtime without it.</summary>
    internal static byte[] Prepare(string password, Func<string, string> normalizeKc)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(PrepareText(password, normalizeKc));
        return bytes.Length <= MaxBytes ? bytes : bytes[..MaxBytes];
    }

    /// <summary>
    /// The SASLprep form of <paramref name="password"/>, before UTF-8 and truncation: what a reader
    /// that does not prepare passwords itself (PdfPig) must be given to open a file this handler wrote.
    /// </summary>
    /// <exception cref="ArgumentException">The password holds a character SASLprep prohibits.</exception>
    /// <exception cref="NotSupportedException">
    /// The password is not ASCII and this runtime has no Unicode normalisation data (globalization-invariant mode).
    /// </exception>
    public static string PrepareText(string password) => PrepareText(password, static text => text.Normalize(NormalizationForm.FormKC));

    private static string PrepareText(string password, Func<string, string> normalizeKc)
    {
        if (!password.AsSpan().ContainsAnyExceptInRange((char)0x20, (char)0x7E))
        {
            return password;
        }

        string mapped = Map(password);
        string normalized = Ascii.IsValid(mapped) ? mapped : Normalize(mapped, normalizeKc);
        foreach (Rune rune in normalized.EnumerateRunes())
        {
            if (Prohibited(rune.Value))
            {
                throw new ArgumentException(
                    string.Create(CultureInfo.InvariantCulture, $"The password contains U+{rune.Value:X4}, which SASLprep (RFC 4013) prohibits."),
                    nameof(password));
            }
        }

        return normalized;
    }

    private static string Map(string password)
    {
        StringBuilder mapped = new(password.Length);
        ReadOnlySpan<char> rest = password;
        while (!rest.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(rest, out Rune rune, out int consumed) != OperationStatus.Done)
            {
                throw new ArgumentException("The password contains an unpaired surrogate, which SASLprep (RFC 4013) prohibits.", nameof(password));
            }

            ReadOnlySpan<char> chars = rest[..consumed];
            rest = rest[consumed..];
            if (MappedToNothing(rune.Value))
            {
                continue;
            }

            if (NonAsciiSpace(rune.Value))
            {
                mapped.Append(' ');
            }
            else
            {
                mapped.Append(chars);
            }
        }

        return mapped.ToString();
    }

    private static string Normalize(string text, Func<string, string> normalizeKc)
    {
        // Globalization-invariant mode returns the input unchanged instead of normalising: a known
        // compatibility ligature tells whether the data is there.
        if (normalizeKc("\uFB01") != "fi")
        {
            throw new NotSupportedException(
                "A non-ASCII password needs Unicode normalisation (SASLprep), which this runtime does not provide "
                + "(globalization-invariant mode). Use an ASCII password, or run with globalization data.");
        }

        return normalizeKc(text);
    }

    /// <summary>RFC 3454 table B.1, "commonly mapped to nothing".</summary>
    private static bool MappedToNothing(int c) =>
        c is 0x00AD or 0x034F or 0x1806 or (>= 0x180B and <= 0x180D) or (>= 0x200B and <= 0x200D) or 0x2060
            or (>= 0xFE00 and <= 0xFE0F) or 0xFEFF;

    /// <summary>RFC 3454 table C.1.2, non-ASCII space characters (U+200B is taken by B.1 first).</summary>
    private static bool NonAsciiSpace(int c) =>
        c is 0x00A0 or 0x1680 or (>= 0x2000 and <= 0x200B) or 0x202F or 0x205F or 0x3000;

    /// <summary>RFC 3454 tables C.2.1 to C.9 (C.5, unpaired surrogates, is refused while mapping).</summary>
    private static bool Prohibited(int c) =>
        (c & 0xFFFE) == 0xFFFE // C.4: U+xFFFE and U+xFFFF in every plane
        || c is <= 0x1F or (>= 0x7F and <= 0x9F) // C.2.1, C.2.2: control characters
            or 0x06DD or 0x070F or 0x180E or 0x200C or 0x200D or 0x2028 or 0x2029 or (>= 0x2060 and <= 0x2063)
            or (>= 0x206A and <= 0x206F) or 0xFEFF or (>= 0x1D173 and <= 0x1D17A) // C.2.2, C.8
            or (>= 0xE000 and <= 0xF8FF) or (>= 0xF0000 and <= 0xFFFFD) or (>= 0x100000 and <= 0x10FFFD) // C.3: private use
            or (>= 0xFDD0 and <= 0xFDEF) // C.4
            or (>= 0xFFF9 and <= 0xFFFD) // C.2.2, C.6: inappropriate for plain text
            or (>= 0x2FF0 and <= 0x2FFB) // C.7: ideographic description
            or 0x0340 or 0x0341 or 0x200E or 0x200F or (>= 0x202A and <= 0x202E) // C.8: display properties
            or 0xE0001 or (>= 0xE0020 and <= 0xE007F); // C.9: tagging
}
