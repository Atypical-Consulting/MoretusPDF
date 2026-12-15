using MoretusPDF.Infrastructure;

namespace MoretusPDF;

/// <summary>
/// Source-compatible stand-in for QuestPDF's global <c>Settings</c>, so that start-up code such as
/// <c>MoretusPDF.Settings.License = LicenseType.Community;</c> compiles. MoretusPDF keeps no mutable global state
/// besides the font registry: every setter accepts and ignores its value, and every getter returns the behaviour
/// MoretusPDF actually has.
/// </summary>
public static class Settings
{
    /// <summary>Ignored: MoretusPDF is MIT licensed and needs no licence key. Always null.</summary>
    public static LicenseType? License
    {
        get => null;
        set => _ = value;
    }

    /// <summary>Ignored. Always false: layout errors are reported by <see cref="DocumentLayoutException"/>.</summary>
    public static bool EnableDebugging
    {
        get => false;
        set => _ = value;
    }

    /// <summary>Ignored. Always false: there is no cache to enable.</summary>
    public static bool EnableCaching
    {
        get => false;
        set => _ = value;
    }

    /// <summary>Ignored. Always false: fonts come only from <see cref="Drawing.FontManager"/>, never from the system.</summary>
    public static bool UseEnvironmentFonts
    {
        get => false;
        set => _ = value;
    }

    /// <summary>Ignored. Always false: a character missing from the font prints as an empty box.</summary>
    public static bool CheckIfAllTextGlyphsAreAvailable
    {
        get => false;
        set => _ = value;
    }
}
