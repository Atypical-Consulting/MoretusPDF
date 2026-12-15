namespace MoretusPDF.Helpers;

#pragma warning disable CA1711, CA1724 // Fonts and CourierNew keep QuestPDF's names so that ports compile unchanged.

/// <summary>
/// Font family names, with the same constant names as QuestPDF's <c>Fonts</c> helper, so that
/// <c>TextStyle.Default.FontFamily(Fonts.Arial)</c> ports unchanged. MoretusPDF never uses system fonts:
/// a family is drawn only once a font registered through <see cref="Drawing.FontManager"/> has that family
/// name (or was registered under it with <see cref="Drawing.FontManager.RegisterFontWithCustomName"/>).
/// Text in a family that is not registered uses the next listed family, else the first registered one.
/// </summary>
public static class Fonts
{
    /// <summary>"Arial".</summary>
    public const string Arial = "Arial";

    /// <summary>"Calibri".</summary>
    public const string Calibri = "Calibri";

    /// <summary>"Candara".</summary>
    public const string Candara = "Candara";

    /// <summary>"Cambria".</summary>
    public const string Cambria = "Cambria";

    /// <summary>"Cambria Math".</summary>
    public const string CambriaMath = "Cambria Math";

    /// <summary>"Consolas".</summary>
    public const string Consolas = "Consolas";

    /// <summary>"Constantia".</summary>
    public const string Constantia = "Constantia";

    /// <summary>"Corbel".</summary>
    public const string Corbel = "Corbel";

    /// <summary>"Courier".</summary>
    public const string Courier = "Courier";

    /// <summary>"Courier New".</summary>
    public const string CourierNew = "Courier New";

    /// <summary>"Georgia".</summary>
    public const string Georgia = "Georgia";

    /// <summary>"Impact".</summary>
    public const string Impact = "Impact";

    /// <summary>"Lato" (QuestPDF's bundled default family; MoretusPDF bundles no font).</summary>
    public const string Lato = "Lato";

    /// <summary>"Lucida Console".</summary>
    public const string LucidaConsole = "Lucida Console";

    /// <summary>"Segoe SD".</summary>
    public const string SegoeSD = "Segoe SD";

    /// <summary>"Segoe UI".</summary>
    public const string SegoeUI = "Segoe UI";

    /// <summary>"Segoe UI Emoji".</summary>
    public const string SegoeUIEmoji = "Segoe UI Emoji";

    /// <summary>"Segoe UI Symbol".</summary>
    public const string SegoeUISymbol = "Segoe UI Symbol";

    /// <summary>"Tahoma".</summary>
    public const string Tahoma = "Tahoma";

    /// <summary>"Times New Roman".</summary>
    public const string TimesNewRoman = "Times New Roman";

    /// <summary>"Times Roman".</summary>
    public const string TimesRoman = "Times Roman";

    /// <summary>"Trebuchet MS".</summary>
    public const string Trebuchet = "Trebuchet MS";

    /// <summary>"Verdana".</summary>
    public const string Verdana = "Verdana";
}
