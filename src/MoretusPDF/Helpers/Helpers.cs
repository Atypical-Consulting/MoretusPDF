using MoretusPDF.Infrastructure;

namespace MoretusPDF.Helpers;

#pragma warning disable CA1707 // ARCH_A … ARCH_E3 keep QuestPDF's names so that ports compile unchanged.

/// <summary>
/// Standard page sizes, in points (1/72 in), portrait unless stated otherwise. Values are computed from the
/// ISO 216/269 millimetre and ANSI/ASME inch definitions, so they are exact to the float rather than rounded
/// to whole points. Use <see cref="PageSize.Landscape"/> to rotate.
/// </summary>
public static class PageSizes
{
    /// <summary>Points per inch (PDF user space unit).</summary>
    public const int PointsPerInch = 72;

    /// <summary>ISO 216/269 A0, 841 × 1189 mm.</summary>
    public static PageSize A0 { get; } = Millimetres(841, 1189);

    /// <summary>ISO 216/269 A1, 594 × 841 mm.</summary>
    public static PageSize A1 { get; } = Millimetres(594, 841);

    /// <summary>ISO 216/269 A2, 420 × 594 mm.</summary>
    public static PageSize A2 { get; } = Millimetres(420, 594);

    /// <summary>ISO 216/269 A3, 297 × 420 mm.</summary>
    public static PageSize A3 { get; } = Millimetres(297, 420);

    /// <summary>ISO 216/269 A4, 210 × 297 mm.</summary>
    public static PageSize A4 { get; } = Millimetres(210, 297);

    /// <summary>ISO 216/269 A5, 148 × 210 mm.</summary>
    public static PageSize A5 { get; } = Millimetres(148, 210);

    /// <summary>ISO 216/269 A6, 105 × 148 mm.</summary>
    public static PageSize A6 { get; } = Millimetres(105, 148);

    /// <summary>ISO 216/269 A7, 74 × 105 mm.</summary>
    public static PageSize A7 { get; } = Millimetres(74, 105);

    /// <summary>ISO 216/269 A8, 52 × 74 mm.</summary>
    public static PageSize A8 { get; } = Millimetres(52, 74);

    /// <summary>ISO 216/269 A9, 37 × 52 mm.</summary>
    public static PageSize A9 { get; } = Millimetres(37, 52);

    /// <summary>ISO 216/269 A10, 26 × 37 mm.</summary>
    public static PageSize A10 { get; } = Millimetres(26, 37);

    /// <summary>ISO 216/269 B0, 1000 × 1414 mm.</summary>
    public static PageSize B0 { get; } = Millimetres(1000, 1414);

    /// <summary>ISO 216/269 B1, 707 × 1000 mm.</summary>
    public static PageSize B1 { get; } = Millimetres(707, 1000);

    /// <summary>ISO 216/269 B2, 500 × 707 mm.</summary>
    public static PageSize B2 { get; } = Millimetres(500, 707);

    /// <summary>ISO 216/269 B3, 353 × 500 mm.</summary>
    public static PageSize B3 { get; } = Millimetres(353, 500);

    /// <summary>ISO 216/269 B4, 250 × 353 mm.</summary>
    public static PageSize B4 { get; } = Millimetres(250, 353);

    /// <summary>ISO 216/269 B5, 176 × 250 mm.</summary>
    public static PageSize B5 { get; } = Millimetres(176, 250);

    /// <summary>ISO 216/269 B6, 125 × 176 mm.</summary>
    public static PageSize B6 { get; } = Millimetres(125, 176);

    /// <summary>ISO 216/269 B7, 88 × 125 mm.</summary>
    public static PageSize B7 { get; } = Millimetres(88, 125);

    /// <summary>ISO 216/269 B8, 62 × 88 mm.</summary>
    public static PageSize B8 { get; } = Millimetres(62, 88);

    /// <summary>ISO 216/269 B9, 44 × 62 mm.</summary>
    public static PageSize B9 { get; } = Millimetres(44, 62);

    /// <summary>ISO 216/269 B10, 31 × 44 mm.</summary>
    public static PageSize B10 { get; } = Millimetres(31, 44);

    /// <summary>ISO 216/269 C0, 917 × 1297 mm.</summary>
    public static PageSize C0 { get; } = Millimetres(917, 1297);

    /// <summary>ISO 216/269 C1, 648 × 917 mm.</summary>
    public static PageSize C1 { get; } = Millimetres(648, 917);

    /// <summary>ISO 216/269 C2, 458 × 648 mm.</summary>
    public static PageSize C2 { get; } = Millimetres(458, 648);

    /// <summary>ISO 216/269 C3, 324 × 458 mm.</summary>
    public static PageSize C3 { get; } = Millimetres(324, 458);

    /// <summary>ISO 216/269 C4, 229 × 324 mm.</summary>
    public static PageSize C4 { get; } = Millimetres(229, 324);

    /// <summary>ISO 216/269 C5, 162 × 229 mm.</summary>
    public static PageSize C5 { get; } = Millimetres(162, 229);

    /// <summary>ISO 216/269 C6, 114 × 162 mm.</summary>
    public static PageSize C6 { get; } = Millimetres(114, 162);

    /// <summary>ISO 216/269 C7, 81 × 114 mm.</summary>
    public static PageSize C7 { get; } = Millimetres(81, 114);

    /// <summary>ISO 216/269 C8, 57 × 81 mm.</summary>
    public static PageSize C8 { get; } = Millimetres(57, 81);

    /// <summary>ISO 216/269 C9, 40 × 57 mm.</summary>
    public static PageSize C9 { get; } = Millimetres(40, 57);

    /// <summary>ISO 216/269 C10, 28 × 40 mm.</summary>
    public static PageSize C10 { get; } = Millimetres(28, 40);

    /// <summary>US No. 10 envelope, 4⅛ × 9½ in.</summary>
    public static PageSize Env10 { get; } = Inches(4.125f, 9.5f);

    /// <summary>ISO C4 envelope, 229 × 324 mm.</summary>
    public static PageSize EnvC4 { get; } = Millimetres(229, 324);

    /// <summary>ISO DL envelope, 110 × 220 mm.</summary>
    public static PageSize EnvDL { get; } = Millimetres(110, 220);

    /// <summary>US Executive, 7¼ × 10½ in.</summary>
    public static PageSize Executive { get; } = Inches(7.25f, 10.5f);

    /// <summary>US Legal, 8½ × 14 in.</summary>
    public static PageSize Legal { get; } = Inches(8.5f, 14);

    /// <summary>US Letter (ANSI A), 8½ × 11 in.</summary>
    public static PageSize Letter { get; } = Inches(8.5f, 11);

    /// <summary>Ledger, 11 × 17 in, portrait like QuestPDF (the print trade often calls the landscape sheet "ledger").</summary>
    public static PageSize Ledger { get; } = Inches(11, 17);

    /// <summary>Tabloid, 17 × 11 in, landscape like QuestPDF (the print trade often calls the portrait sheet "tabloid").</summary>
    public static PageSize Tabloid { get; } = Inches(17, 11);

    /// <summary>Japanese (JIS) postcard, 100 × 148 mm.</summary>
    public static PageSize Postcard { get; } = Millimetres(100, 148);

    /// <summary>ANSI/ASME Y14.1 Architectural A, 9 × 12 in.</summary>
    public static PageSize ARCH_A { get; } = Inches(9, 12);

    /// <summary>Architectural B, 12 × 18 in.</summary>
    public static PageSize ARCH_B { get; } = Inches(12, 18);

    /// <summary>Architectural C, 18 × 24 in.</summary>
    public static PageSize ARCH_C { get; } = Inches(18, 24);

    /// <summary>Architectural D, 24 × 36 in.</summary>
    public static PageSize ARCH_D { get; } = Inches(24, 36);

    /// <summary>Architectural E, 36 × 48 in.</summary>
    public static PageSize ARCH_E { get; } = Inches(36, 48);

    /// <summary>Architectural E1, 30 × 42 in.</summary>
    public static PageSize ARCH_E1 { get; } = Inches(30, 42);

    /// <summary>Architectural E2, 26 × 38 in.</summary>
    public static PageSize ARCH_E2 { get; } = Inches(26, 38);

    /// <summary>Architectural E3, 27 × 39 in.</summary>
    public static PageSize ARCH_E3 { get; } = Inches(27, 39);

    private static PageSize Millimetres(float width, float height) => new(width, height, Unit.Millimetre);

    private static PageSize Inches(float width, float height) => new(width, height, Unit.Inch);
}

#pragma warning restore CA1707

#pragma warning disable CA1034, CA1724 // Nested palettes and the 'Colors' name mirror QuestPDF for a mechanical port.

/// <summary>
/// The Material Design (2014) colour palette as "#RRGGBB" strings, with QuestPDF's shade names:
/// Lighten5…Lighten1 = 50…400, Medium = 500, Darken1…Darken4 = 600…900, Accent1…Accent4 = A100, A200, A400, A700
/// (Brown, Grey and BlueGrey have no accents). Any "#RGB", "#ARGB", "#RRGGBB" or "#AARRGGBB" string is accepted wherever
/// a colour is expected.
/// </summary>
/// <remarks>
/// Values come from Google's published Material palette: https://m2.material.io/design/color/the-color-system.html
/// (2014 guidelines: https://material.io/archive/guidelines/style/color.html), as machine-readable in Google's
/// material-design-lite src/_color-definitions.scss (Apache-2.0).
/// </remarks>
public static class Colors
{
    /// <summary>#000000.</summary>
    public const string Black = "#000000";

    /// <summary>#FFFFFF.</summary>
    public const string White = "#FFFFFF";

    /// <summary>Fully transparent: nothing is painted.</summary>
    public const string Transparent = "#00000000";

    /// <summary>Material red palette.</summary>
    public static class Red
    {
        /// <summary>#FFEBEE (Material red 50).</summary>
        public const string Lighten5 = "#FFEBEE";

        /// <summary>#FFCDD2 (Material red 100).</summary>
        public const string Lighten4 = "#FFCDD2";

        /// <summary>#EF9A9A (Material red 200).</summary>
        public const string Lighten3 = "#EF9A9A";

        /// <summary>#E57373 (Material red 300).</summary>
        public const string Lighten2 = "#E57373";

        /// <summary>#EF5350 (Material red 400).</summary>
        public const string Lighten1 = "#EF5350";

        /// <summary>#F44336 (Material red 500).</summary>
        public const string Medium = "#F44336";

        /// <summary>#E53935 (Material red 600).</summary>
        public const string Darken1 = "#E53935";

        /// <summary>#D32F2F (Material red 700).</summary>
        public const string Darken2 = "#D32F2F";

        /// <summary>#C62828 (Material red 800).</summary>
        public const string Darken3 = "#C62828";

        /// <summary>#B71C1C (Material red 900).</summary>
        public const string Darken4 = "#B71C1C";

        /// <summary>#FF8A80 (Material red A100).</summary>
        public const string Accent1 = "#FF8A80";

        /// <summary>#FF5252 (Material red A200).</summary>
        public const string Accent2 = "#FF5252";

        /// <summary>#FF1744 (Material red A400).</summary>
        public const string Accent3 = "#FF1744";

        /// <summary>#D50000 (Material red A700).</summary>
        public const string Accent4 = "#D50000";
    }

    /// <summary>Material pink palette.</summary>
    public static class Pink
    {
        /// <summary>#FCE4EC (Material pink 50).</summary>
        public const string Lighten5 = "#FCE4EC";

        /// <summary>#F8BBD0 (Material pink 100).</summary>
        public const string Lighten4 = "#F8BBD0";

        /// <summary>#F48FB1 (Material pink 200).</summary>
        public const string Lighten3 = "#F48FB1";

        /// <summary>#F06292 (Material pink 300).</summary>
        public const string Lighten2 = "#F06292";

        /// <summary>#EC407A (Material pink 400).</summary>
        public const string Lighten1 = "#EC407A";

        /// <summary>#E91E63 (Material pink 500).</summary>
        public const string Medium = "#E91E63";

        /// <summary>#D81B60 (Material pink 600).</summary>
        public const string Darken1 = "#D81B60";

        /// <summary>#C2185B (Material pink 700).</summary>
        public const string Darken2 = "#C2185B";

        /// <summary>#AD1457 (Material pink 800).</summary>
        public const string Darken3 = "#AD1457";

        /// <summary>#880E4F (Material pink 900).</summary>
        public const string Darken4 = "#880E4F";

        /// <summary>#FF80AB (Material pink A100).</summary>
        public const string Accent1 = "#FF80AB";

        /// <summary>#FF4081 (Material pink A200).</summary>
        public const string Accent2 = "#FF4081";

        /// <summary>#F50057 (Material pink A400).</summary>
        public const string Accent3 = "#F50057";

        /// <summary>#C51162 (Material pink A700).</summary>
        public const string Accent4 = "#C51162";
    }

    /// <summary>Material purple palette.</summary>
    public static class Purple
    {
        /// <summary>#F3E5F5 (Material purple 50).</summary>
        public const string Lighten5 = "#F3E5F5";

        /// <summary>#E1BEE7 (Material purple 100).</summary>
        public const string Lighten4 = "#E1BEE7";

        /// <summary>#CE93D8 (Material purple 200).</summary>
        public const string Lighten3 = "#CE93D8";

        /// <summary>#BA68C8 (Material purple 300).</summary>
        public const string Lighten2 = "#BA68C8";

        /// <summary>#AB47BC (Material purple 400).</summary>
        public const string Lighten1 = "#AB47BC";

        /// <summary>#9C27B0 (Material purple 500).</summary>
        public const string Medium = "#9C27B0";

        /// <summary>#8E24AA (Material purple 600).</summary>
        public const string Darken1 = "#8E24AA";

        /// <summary>#7B1FA2 (Material purple 700).</summary>
        public const string Darken2 = "#7B1FA2";

        /// <summary>#6A1B9A (Material purple 800).</summary>
        public const string Darken3 = "#6A1B9A";

        /// <summary>#4A148C (Material purple 900).</summary>
        public const string Darken4 = "#4A148C";

        /// <summary>#EA80FC (Material purple A100).</summary>
        public const string Accent1 = "#EA80FC";

        /// <summary>#E040FB (Material purple A200).</summary>
        public const string Accent2 = "#E040FB";

        /// <summary>#D500F9 (Material purple A400).</summary>
        public const string Accent3 = "#D500F9";

        /// <summary>#AA00FF (Material purple A700).</summary>
        public const string Accent4 = "#AA00FF";
    }

    /// <summary>Material deep purple palette.</summary>
    public static class DeepPurple
    {
        /// <summary>#EDE7F6 (Material deep-purple 50).</summary>
        public const string Lighten5 = "#EDE7F6";

        /// <summary>#D1C4E9 (Material deep-purple 100).</summary>
        public const string Lighten4 = "#D1C4E9";

        /// <summary>#B39DDB (Material deep-purple 200).</summary>
        public const string Lighten3 = "#B39DDB";

        /// <summary>#9575CD (Material deep-purple 300).</summary>
        public const string Lighten2 = "#9575CD";

        /// <summary>#7E57C2 (Material deep-purple 400).</summary>
        public const string Lighten1 = "#7E57C2";

        /// <summary>#673AB7 (Material deep-purple 500).</summary>
        public const string Medium = "#673AB7";

        /// <summary>#5E35B1 (Material deep-purple 600).</summary>
        public const string Darken1 = "#5E35B1";

        /// <summary>#512DA8 (Material deep-purple 700).</summary>
        public const string Darken2 = "#512DA8";

        /// <summary>#4527A0 (Material deep-purple 800).</summary>
        public const string Darken3 = "#4527A0";

        /// <summary>#311B92 (Material deep-purple 900).</summary>
        public const string Darken4 = "#311B92";

        /// <summary>#B388FF (Material deep-purple A100).</summary>
        public const string Accent1 = "#B388FF";

        /// <summary>#7C4DFF (Material deep-purple A200).</summary>
        public const string Accent2 = "#7C4DFF";

        /// <summary>#651FFF (Material deep-purple A400).</summary>
        public const string Accent3 = "#651FFF";

        /// <summary>#6200EA (Material deep-purple A700).</summary>
        public const string Accent4 = "#6200EA";
    }

    /// <summary>Material indigo palette.</summary>
    public static class Indigo
    {
        /// <summary>#E8EAF6 (Material indigo 50).</summary>
        public const string Lighten5 = "#E8EAF6";

        /// <summary>#C5CAE9 (Material indigo 100).</summary>
        public const string Lighten4 = "#C5CAE9";

        /// <summary>#9FA8DA (Material indigo 200).</summary>
        public const string Lighten3 = "#9FA8DA";

        /// <summary>#7986CB (Material indigo 300).</summary>
        public const string Lighten2 = "#7986CB";

        /// <summary>#5C6BC0 (Material indigo 400).</summary>
        public const string Lighten1 = "#5C6BC0";

        /// <summary>#3F51B5 (Material indigo 500).</summary>
        public const string Medium = "#3F51B5";

        /// <summary>#3949AB (Material indigo 600).</summary>
        public const string Darken1 = "#3949AB";

        /// <summary>#303F9F (Material indigo 700).</summary>
        public const string Darken2 = "#303F9F";

        /// <summary>#283593 (Material indigo 800).</summary>
        public const string Darken3 = "#283593";

        /// <summary>#1A237E (Material indigo 900).</summary>
        public const string Darken4 = "#1A237E";

        /// <summary>#8C9EFF (Material indigo A100).</summary>
        public const string Accent1 = "#8C9EFF";

        /// <summary>#536DFE (Material indigo A200).</summary>
        public const string Accent2 = "#536DFE";

        /// <summary>#3D5AFE (Material indigo A400).</summary>
        public const string Accent3 = "#3D5AFE";

        /// <summary>#304FFE (Material indigo A700).</summary>
        public const string Accent4 = "#304FFE";
    }

    /// <summary>Material blue palette.</summary>
    public static class Blue
    {
        /// <summary>#E3F2FD (Material blue 50).</summary>
        public const string Lighten5 = "#E3F2FD";

        /// <summary>#BBDEFB (Material blue 100).</summary>
        public const string Lighten4 = "#BBDEFB";

        /// <summary>#90CAF9 (Material blue 200).</summary>
        public const string Lighten3 = "#90CAF9";

        /// <summary>#64B5F6 (Material blue 300).</summary>
        public const string Lighten2 = "#64B5F6";

        /// <summary>#42A5F5 (Material blue 400).</summary>
        public const string Lighten1 = "#42A5F5";

        /// <summary>#2196F3 (Material blue 500).</summary>
        public const string Medium = "#2196F3";

        /// <summary>#1E88E5 (Material blue 600).</summary>
        public const string Darken1 = "#1E88E5";

        /// <summary>#1976D2 (Material blue 700).</summary>
        public const string Darken2 = "#1976D2";

        /// <summary>#1565C0 (Material blue 800).</summary>
        public const string Darken3 = "#1565C0";

        /// <summary>#0D47A1 (Material blue 900).</summary>
        public const string Darken4 = "#0D47A1";

        /// <summary>#82B1FF (Material blue A100).</summary>
        public const string Accent1 = "#82B1FF";

        /// <summary>#448AFF (Material blue A200).</summary>
        public const string Accent2 = "#448AFF";

        /// <summary>#2979FF (Material blue A400).</summary>
        public const string Accent3 = "#2979FF";

        /// <summary>#2962FF (Material blue A700).</summary>
        public const string Accent4 = "#2962FF";
    }

    /// <summary>Material light blue palette.</summary>
    public static class LightBlue
    {
        /// <summary>#E1F5FE (Material light-blue 50).</summary>
        public const string Lighten5 = "#E1F5FE";

        /// <summary>#B3E5FC (Material light-blue 100).</summary>
        public const string Lighten4 = "#B3E5FC";

        /// <summary>#81D4FA (Material light-blue 200).</summary>
        public const string Lighten3 = "#81D4FA";

        /// <summary>#4FC3F7 (Material light-blue 300).</summary>
        public const string Lighten2 = "#4FC3F7";

        /// <summary>#29B6F6 (Material light-blue 400).</summary>
        public const string Lighten1 = "#29B6F6";

        /// <summary>#03A9F4 (Material light-blue 500).</summary>
        public const string Medium = "#03A9F4";

        /// <summary>#039BE5 (Material light-blue 600).</summary>
        public const string Darken1 = "#039BE5";

        /// <summary>#0288D1 (Material light-blue 700).</summary>
        public const string Darken2 = "#0288D1";

        /// <summary>#0277BD (Material light-blue 800).</summary>
        public const string Darken3 = "#0277BD";

        /// <summary>#01579B (Material light-blue 900).</summary>
        public const string Darken4 = "#01579B";

        /// <summary>#80D8FF (Material light-blue A100).</summary>
        public const string Accent1 = "#80D8FF";

        /// <summary>#40C4FF (Material light-blue A200).</summary>
        public const string Accent2 = "#40C4FF";

        /// <summary>#00B0FF (Material light-blue A400).</summary>
        public const string Accent3 = "#00B0FF";

        /// <summary>#0091EA (Material light-blue A700).</summary>
        public const string Accent4 = "#0091EA";
    }

    /// <summary>Material cyan palette.</summary>
    public static class Cyan
    {
        /// <summary>#E0F7FA (Material cyan 50).</summary>
        public const string Lighten5 = "#E0F7FA";

        /// <summary>#B2EBF2 (Material cyan 100).</summary>
        public const string Lighten4 = "#B2EBF2";

        /// <summary>#80DEEA (Material cyan 200).</summary>
        public const string Lighten3 = "#80DEEA";

        /// <summary>#4DD0E1 (Material cyan 300).</summary>
        public const string Lighten2 = "#4DD0E1";

        /// <summary>#26C6DA (Material cyan 400).</summary>
        public const string Lighten1 = "#26C6DA";

        /// <summary>#00BCD4 (Material cyan 500).</summary>
        public const string Medium = "#00BCD4";

        /// <summary>#00ACC1 (Material cyan 600).</summary>
        public const string Darken1 = "#00ACC1";

        /// <summary>#0097A7 (Material cyan 700).</summary>
        public const string Darken2 = "#0097A7";

        /// <summary>#00838F (Material cyan 800).</summary>
        public const string Darken3 = "#00838F";

        /// <summary>#006064 (Material cyan 900).</summary>
        public const string Darken4 = "#006064";

        /// <summary>#84FFFF (Material cyan A100).</summary>
        public const string Accent1 = "#84FFFF";

        /// <summary>#18FFFF (Material cyan A200).</summary>
        public const string Accent2 = "#18FFFF";

        /// <summary>#00E5FF (Material cyan A400).</summary>
        public const string Accent3 = "#00E5FF";

        /// <summary>#00B8D4 (Material cyan A700).</summary>
        public const string Accent4 = "#00B8D4";
    }

    /// <summary>Material teal palette.</summary>
    public static class Teal
    {
        /// <summary>#E0F2F1 (Material teal 50).</summary>
        public const string Lighten5 = "#E0F2F1";

        /// <summary>#B2DFDB (Material teal 100).</summary>
        public const string Lighten4 = "#B2DFDB";

        /// <summary>#80CBC4 (Material teal 200).</summary>
        public const string Lighten3 = "#80CBC4";

        /// <summary>#4DB6AC (Material teal 300).</summary>
        public const string Lighten2 = "#4DB6AC";

        /// <summary>#26A69A (Material teal 400).</summary>
        public const string Lighten1 = "#26A69A";

        /// <summary>#009688 (Material teal 500).</summary>
        public const string Medium = "#009688";

        /// <summary>#00897B (Material teal 600).</summary>
        public const string Darken1 = "#00897B";

        /// <summary>#00796B (Material teal 700).</summary>
        public const string Darken2 = "#00796B";

        /// <summary>#00695C (Material teal 800).</summary>
        public const string Darken3 = "#00695C";

        /// <summary>#004D40 (Material teal 900).</summary>
        public const string Darken4 = "#004D40";

        /// <summary>#A7FFEB (Material teal A100).</summary>
        public const string Accent1 = "#A7FFEB";

        /// <summary>#64FFDA (Material teal A200).</summary>
        public const string Accent2 = "#64FFDA";

        /// <summary>#1DE9B6 (Material teal A400).</summary>
        public const string Accent3 = "#1DE9B6";

        /// <summary>#00BFA5 (Material teal A700).</summary>
        public const string Accent4 = "#00BFA5";
    }

    /// <summary>Material green palette.</summary>
    public static class Green
    {
        /// <summary>#E8F5E9 (Material green 50).</summary>
        public const string Lighten5 = "#E8F5E9";

        /// <summary>#C8E6C9 (Material green 100).</summary>
        public const string Lighten4 = "#C8E6C9";

        /// <summary>#A5D6A7 (Material green 200).</summary>
        public const string Lighten3 = "#A5D6A7";

        /// <summary>#81C784 (Material green 300).</summary>
        public const string Lighten2 = "#81C784";

        /// <summary>#66BB6A (Material green 400).</summary>
        public const string Lighten1 = "#66BB6A";

        /// <summary>#4CAF50 (Material green 500).</summary>
        public const string Medium = "#4CAF50";

        /// <summary>#43A047 (Material green 600).</summary>
        public const string Darken1 = "#43A047";

        /// <summary>#388E3C (Material green 700).</summary>
        public const string Darken2 = "#388E3C";

        /// <summary>#2E7D32 (Material green 800).</summary>
        public const string Darken3 = "#2E7D32";

        /// <summary>#1B5E20 (Material green 900).</summary>
        public const string Darken4 = "#1B5E20";

        /// <summary>#B9F6CA (Material green A100).</summary>
        public const string Accent1 = "#B9F6CA";

        /// <summary>#69F0AE (Material green A200).</summary>
        public const string Accent2 = "#69F0AE";

        /// <summary>#00E676 (Material green A400).</summary>
        public const string Accent3 = "#00E676";

        /// <summary>#00C853 (Material green A700).</summary>
        public const string Accent4 = "#00C853";
    }

    /// <summary>Material light green palette.</summary>
    public static class LightGreen
    {
        /// <summary>#F1F8E9 (Material light-green 50).</summary>
        public const string Lighten5 = "#F1F8E9";

        /// <summary>#DCEDC8 (Material light-green 100).</summary>
        public const string Lighten4 = "#DCEDC8";

        /// <summary>#C5E1A5 (Material light-green 200).</summary>
        public const string Lighten3 = "#C5E1A5";

        /// <summary>#AED581 (Material light-green 300).</summary>
        public const string Lighten2 = "#AED581";

        /// <summary>#9CCC65 (Material light-green 400).</summary>
        public const string Lighten1 = "#9CCC65";

        /// <summary>#8BC34A (Material light-green 500).</summary>
        public const string Medium = "#8BC34A";

        /// <summary>#7CB342 (Material light-green 600).</summary>
        public const string Darken1 = "#7CB342";

        /// <summary>#689F38 (Material light-green 700).</summary>
        public const string Darken2 = "#689F38";

        /// <summary>#558B2F (Material light-green 800).</summary>
        public const string Darken3 = "#558B2F";

        /// <summary>#33691E (Material light-green 900).</summary>
        public const string Darken4 = "#33691E";

        /// <summary>#CCFF90 (Material light-green A100).</summary>
        public const string Accent1 = "#CCFF90";

        /// <summary>#B2FF59 (Material light-green A200).</summary>
        public const string Accent2 = "#B2FF59";

        /// <summary>#76FF03 (Material light-green A400).</summary>
        public const string Accent3 = "#76FF03";

        /// <summary>#64DD17 (Material light-green A700).</summary>
        public const string Accent4 = "#64DD17";
    }

    /// <summary>Material lime palette.</summary>
    public static class Lime
    {
        /// <summary>#F9FBE7 (Material lime 50).</summary>
        public const string Lighten5 = "#F9FBE7";

        /// <summary>#F0F4C3 (Material lime 100).</summary>
        public const string Lighten4 = "#F0F4C3";

        /// <summary>#E6EE9C (Material lime 200).</summary>
        public const string Lighten3 = "#E6EE9C";

        /// <summary>#DCE775 (Material lime 300).</summary>
        public const string Lighten2 = "#DCE775";

        /// <summary>#D4E157 (Material lime 400).</summary>
        public const string Lighten1 = "#D4E157";

        /// <summary>#CDDC39 (Material lime 500).</summary>
        public const string Medium = "#CDDC39";

        /// <summary>#C0CA33 (Material lime 600).</summary>
        public const string Darken1 = "#C0CA33";

        /// <summary>#AFB42B (Material lime 700).</summary>
        public const string Darken2 = "#AFB42B";

        /// <summary>#9E9D24 (Material lime 800).</summary>
        public const string Darken3 = "#9E9D24";

        /// <summary>#827717 (Material lime 900).</summary>
        public const string Darken4 = "#827717";

        /// <summary>#F4FF81 (Material lime A100).</summary>
        public const string Accent1 = "#F4FF81";

        /// <summary>#EEFF41 (Material lime A200).</summary>
        public const string Accent2 = "#EEFF41";

        /// <summary>#C6FF00 (Material lime A400).</summary>
        public const string Accent3 = "#C6FF00";

        /// <summary>#AEEA00 (Material lime A700).</summary>
        public const string Accent4 = "#AEEA00";
    }

    /// <summary>Material yellow palette.</summary>
    public static class Yellow
    {
        /// <summary>#FFFDE7 (Material yellow 50).</summary>
        public const string Lighten5 = "#FFFDE7";

        /// <summary>#FFF9C4 (Material yellow 100).</summary>
        public const string Lighten4 = "#FFF9C4";

        /// <summary>#FFF59D (Material yellow 200).</summary>
        public const string Lighten3 = "#FFF59D";

        /// <summary>#FFF176 (Material yellow 300).</summary>
        public const string Lighten2 = "#FFF176";

        /// <summary>#FFEE58 (Material yellow 400).</summary>
        public const string Lighten1 = "#FFEE58";

        /// <summary>#FFEB3B (Material yellow 500).</summary>
        public const string Medium = "#FFEB3B";

        /// <summary>#FDD835 (Material yellow 600).</summary>
        public const string Darken1 = "#FDD835";

        /// <summary>#FBC02D (Material yellow 700).</summary>
        public const string Darken2 = "#FBC02D";

        /// <summary>#F9A825 (Material yellow 800).</summary>
        public const string Darken3 = "#F9A825";

        /// <summary>#F57F17 (Material yellow 900).</summary>
        public const string Darken4 = "#F57F17";

        /// <summary>#FFFF8D (Material yellow A100).</summary>
        public const string Accent1 = "#FFFF8D";

        /// <summary>#FFFF00 (Material yellow A200).</summary>
        public const string Accent2 = "#FFFF00";

        /// <summary>#FFEA00 (Material yellow A400).</summary>
        public const string Accent3 = "#FFEA00";

        /// <summary>#FFD600 (Material yellow A700).</summary>
        public const string Accent4 = "#FFD600";
    }

    /// <summary>Material amber palette.</summary>
    public static class Amber
    {
        /// <summary>#FFF8E1 (Material amber 50).</summary>
        public const string Lighten5 = "#FFF8E1";

        /// <summary>#FFECB3 (Material amber 100).</summary>
        public const string Lighten4 = "#FFECB3";

        /// <summary>#FFE082 (Material amber 200).</summary>
        public const string Lighten3 = "#FFE082";

        /// <summary>#FFD54F (Material amber 300).</summary>
        public const string Lighten2 = "#FFD54F";

        /// <summary>#FFCA28 (Material amber 400).</summary>
        public const string Lighten1 = "#FFCA28";

        /// <summary>#FFC107 (Material amber 500).</summary>
        public const string Medium = "#FFC107";

        /// <summary>#FFB300 (Material amber 600).</summary>
        public const string Darken1 = "#FFB300";

        /// <summary>#FFA000 (Material amber 700).</summary>
        public const string Darken2 = "#FFA000";

        /// <summary>#FF8F00 (Material amber 800).</summary>
        public const string Darken3 = "#FF8F00";

        /// <summary>#FF6F00 (Material amber 900).</summary>
        public const string Darken4 = "#FF6F00";

        /// <summary>#FFE57F (Material amber A100).</summary>
        public const string Accent1 = "#FFE57F";

        /// <summary>#FFD740 (Material amber A200).</summary>
        public const string Accent2 = "#FFD740";

        /// <summary>#FFC400 (Material amber A400).</summary>
        public const string Accent3 = "#FFC400";

        /// <summary>#FFAB00 (Material amber A700).</summary>
        public const string Accent4 = "#FFAB00";
    }

    /// <summary>Material orange palette.</summary>
    public static class Orange
    {
        /// <summary>#FFF3E0 (Material orange 50).</summary>
        public const string Lighten5 = "#FFF3E0";

        /// <summary>#FFE0B2 (Material orange 100).</summary>
        public const string Lighten4 = "#FFE0B2";

        /// <summary>#FFCC80 (Material orange 200).</summary>
        public const string Lighten3 = "#FFCC80";

        /// <summary>#FFB74D (Material orange 300).</summary>
        public const string Lighten2 = "#FFB74D";

        /// <summary>#FFA726 (Material orange 400).</summary>
        public const string Lighten1 = "#FFA726";

        /// <summary>#FF9800 (Material orange 500).</summary>
        public const string Medium = "#FF9800";

        /// <summary>#FB8C00 (Material orange 600).</summary>
        public const string Darken1 = "#FB8C00";

        /// <summary>#F57C00 (Material orange 700).</summary>
        public const string Darken2 = "#F57C00";

        /// <summary>#EF6C00 (Material orange 800).</summary>
        public const string Darken3 = "#EF6C00";

        /// <summary>#E65100 (Material orange 900).</summary>
        public const string Darken4 = "#E65100";

        /// <summary>#FFD180 (Material orange A100).</summary>
        public const string Accent1 = "#FFD180";

        /// <summary>#FFAB40 (Material orange A200).</summary>
        public const string Accent2 = "#FFAB40";

        /// <summary>#FF9100 (Material orange A400).</summary>
        public const string Accent3 = "#FF9100";

        /// <summary>#FF6D00 (Material orange A700).</summary>
        public const string Accent4 = "#FF6D00";
    }

    /// <summary>Material deep orange palette.</summary>
    public static class DeepOrange
    {
        /// <summary>#FBE9E7 (Material deep-orange 50).</summary>
        public const string Lighten5 = "#FBE9E7";

        /// <summary>#FFCCBC (Material deep-orange 100).</summary>
        public const string Lighten4 = "#FFCCBC";

        /// <summary>#FFAB91 (Material deep-orange 200).</summary>
        public const string Lighten3 = "#FFAB91";

        /// <summary>#FF8A65 (Material deep-orange 300).</summary>
        public const string Lighten2 = "#FF8A65";

        /// <summary>#FF7043 (Material deep-orange 400).</summary>
        public const string Lighten1 = "#FF7043";

        /// <summary>#FF5722 (Material deep-orange 500).</summary>
        public const string Medium = "#FF5722";

        /// <summary>#F4511E (Material deep-orange 600).</summary>
        public const string Darken1 = "#F4511E";

        /// <summary>#E64A19 (Material deep-orange 700).</summary>
        public const string Darken2 = "#E64A19";

        /// <summary>#D84315 (Material deep-orange 800).</summary>
        public const string Darken3 = "#D84315";

        /// <summary>#BF360C (Material deep-orange 900).</summary>
        public const string Darken4 = "#BF360C";

        /// <summary>#FF9E80 (Material deep-orange A100).</summary>
        public const string Accent1 = "#FF9E80";

        /// <summary>#FF6E40 (Material deep-orange A200).</summary>
        public const string Accent2 = "#FF6E40";

        /// <summary>#FF3D00 (Material deep-orange A400).</summary>
        public const string Accent3 = "#FF3D00";

        /// <summary>#DD2C00 (Material deep-orange A700).</summary>
        public const string Accent4 = "#DD2C00";
    }

    /// <summary>Material brown palette.</summary>
    public static class Brown
    {
        /// <summary>#EFEBE9 (Material brown 50).</summary>
        public const string Lighten5 = "#EFEBE9";

        /// <summary>#D7CCC8 (Material brown 100).</summary>
        public const string Lighten4 = "#D7CCC8";

        /// <summary>#BCAAA4 (Material brown 200).</summary>
        public const string Lighten3 = "#BCAAA4";

        /// <summary>#A1887F (Material brown 300).</summary>
        public const string Lighten2 = "#A1887F";

        /// <summary>#8D6E63 (Material brown 400).</summary>
        public const string Lighten1 = "#8D6E63";

        /// <summary>#795548 (Material brown 500).</summary>
        public const string Medium = "#795548";

        /// <summary>#6D4C41 (Material brown 600).</summary>
        public const string Darken1 = "#6D4C41";

        /// <summary>#5D4037 (Material brown 700).</summary>
        public const string Darken2 = "#5D4037";

        /// <summary>#4E342E (Material brown 800).</summary>
        public const string Darken3 = "#4E342E";

        /// <summary>#3E2723 (Material brown 900).</summary>
        public const string Darken4 = "#3E2723";
    }

    /// <summary>Material grey palette.</summary>
    public static class Grey
    {
        /// <summary>#FAFAFA (Material grey 50).</summary>
        public const string Lighten5 = "#FAFAFA";

        /// <summary>#F5F5F5 (Material grey 100).</summary>
        public const string Lighten4 = "#F5F5F5";

        /// <summary>#EEEEEE (Material grey 200).</summary>
        public const string Lighten3 = "#EEEEEE";

        /// <summary>#E0E0E0 (Material grey 300).</summary>
        public const string Lighten2 = "#E0E0E0";

        /// <summary>#BDBDBD (Material grey 400).</summary>
        public const string Lighten1 = "#BDBDBD";

        /// <summary>#9E9E9E (Material grey 500).</summary>
        public const string Medium = "#9E9E9E";

        /// <summary>#757575 (Material grey 600).</summary>
        public const string Darken1 = "#757575";

        /// <summary>#616161 (Material grey 700).</summary>
        public const string Darken2 = "#616161";

        /// <summary>#424242 (Material grey 800).</summary>
        public const string Darken3 = "#424242";

        /// <summary>#212121 (Material grey 900).</summary>
        public const string Darken4 = "#212121";
    }

    /// <summary>Material blue grey palette.</summary>
    public static class BlueGrey
    {
        /// <summary>#ECEFF1 (Material blue-grey 50).</summary>
        public const string Lighten5 = "#ECEFF1";

        /// <summary>#CFD8DC (Material blue-grey 100).</summary>
        public const string Lighten4 = "#CFD8DC";

        /// <summary>#B0BEC5 (Material blue-grey 200).</summary>
        public const string Lighten3 = "#B0BEC5";

        /// <summary>#90A4AE (Material blue-grey 300).</summary>
        public const string Lighten2 = "#90A4AE";

        /// <summary>#78909C (Material blue-grey 400).</summary>
        public const string Lighten1 = "#78909C";

        /// <summary>#607D8B (Material blue-grey 500).</summary>
        public const string Medium = "#607D8B";

        /// <summary>#546E7A (Material blue-grey 600).</summary>
        public const string Darken1 = "#546E7A";

        /// <summary>#455A64 (Material blue-grey 700).</summary>
        public const string Darken2 = "#455A64";

        /// <summary>#37474F (Material blue-grey 800).</summary>
        public const string Darken3 = "#37474F";

        /// <summary>#263238 (Material blue-grey 900).</summary>
        public const string Darken4 = "#263238";
    }

}

#pragma warning restore CA1034, CA1724
