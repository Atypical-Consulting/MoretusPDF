using MoretusPDF.Infrastructure;

namespace MoretusPDF.Helpers;

/// <summary>Standard page sizes, in points.</summary>
public static class PageSizes
{
    /// <summary>ISO A3, 297 × 420 mm.</summary>
    public static PageSize A3 { get; } = new(841.89f, 1190.55f);

    /// <summary>ISO A4, 210 × 297 mm.</summary>
    public static PageSize A4 { get; } = new(595.28f, 841.89f);

    /// <summary>ISO A5, 148 × 210 mm.</summary>
    public static PageSize A5 { get; } = new(419.53f, 595.28f);

    /// <summary>US Letter, 8.5 × 11 in.</summary>
    public static PageSize Letter { get; } = new(612f, 792f);
}

#pragma warning disable CA1034, CA1724 // Nested palettes and the 'Colors' name mirror QuestPDF for a mechanical port.

/// <summary>
/// Named colours as hex strings (#RRGGBB). Only the common subset; any "#RGB", "#RRGGBB" or
/// "#AARRGGBB" string is accepted wherever a colour is expected.
/// </summary>
public static class Colors
{
    /// <summary>#000000.</summary>
    public const string Black = "#000000";

    /// <summary>#FFFFFF.</summary>
    public const string White = "#FFFFFF";

    /// <summary>Fully transparent: nothing is painted.</summary>
    public const string Transparent = "#00000000";

    /// <summary>Material grey palette.</summary>
    public static class Grey
    {
        /// <summary>#9E9E9E.</summary>
        public const string Medium = "#9E9E9E";

        /// <summary>#BDBDBD.</summary>
        public const string Lighten1 = "#BDBDBD";

        /// <summary>#E0E0E0.</summary>
        public const string Lighten2 = "#E0E0E0";

        /// <summary>#EEEEEE.</summary>
        public const string Lighten3 = "#EEEEEE";

        /// <summary>#F5F5F5.</summary>
        public const string Lighten4 = "#F5F5F5";

        /// <summary>#FAFAFA.</summary>
        public const string Lighten5 = "#FAFAFA";

        /// <summary>#757575.</summary>
        public const string Darken1 = "#757575";

        /// <summary>#616161.</summary>
        public const string Darken2 = "#616161";

        /// <summary>#424242.</summary>
        public const string Darken3 = "#424242";

        /// <summary>#212121.</summary>
        public const string Darken4 = "#212121";
    }

    /// <summary>Material blue palette (main shades).</summary>
    public static class Blue
    {
        /// <summary>#2196F3.</summary>
        public const string Medium = "#2196F3";

        /// <summary>#BBDEFB.</summary>
        public const string Lighten4 = "#BBDEFB";

        /// <summary>#1976D2.</summary>
        public const string Darken2 = "#1976D2";

        /// <summary>#0D47A1.</summary>
        public const string Darken4 = "#0D47A1";
    }

    /// <summary>Material red palette (main shades).</summary>
    public static class Red
    {
        /// <summary>#F44336.</summary>
        public const string Medium = "#F44336";

        /// <summary>#FFCDD2.</summary>
        public const string Lighten4 = "#FFCDD2";

        /// <summary>#D32F2F.</summary>
        public const string Darken2 = "#D32F2F";
    }

    /// <summary>Material green palette (main shades).</summary>
    public static class Green
    {
        /// <summary>#4CAF50.</summary>
        public const string Medium = "#4CAF50";

        /// <summary>#C8E6C9.</summary>
        public const string Lighten4 = "#C8E6C9";

        /// <summary>#388E3C.</summary>
        public const string Darken2 = "#388E3C";
    }
}

#pragma warning restore CA1034, CA1724
