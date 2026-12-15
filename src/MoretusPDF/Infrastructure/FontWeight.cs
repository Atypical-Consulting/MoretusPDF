namespace MoretusPDF.Infrastructure;

/// <summary>Font weights, as CSS numeric weights (same names and values as QuestPDF).</summary>
#pragma warning disable CA1008 // QuestPDF parity: FontWeight has no zero member, every value is a CSS weight.
public enum FontWeight
#pragma warning restore CA1008
{
    /// <summary>100.</summary>
    Thin = 100,

    /// <summary>200.</summary>
    ExtraLight = 200,

    /// <summary>300.</summary>
    Light = 300,

    /// <summary>400, the regular weight.</summary>
    Normal = 400,

    /// <summary>500.</summary>
    Medium = 500,

    /// <summary>600.</summary>
    SemiBold = 600,

    /// <summary>700.</summary>
    Bold = 700,

    /// <summary>800.</summary>
    ExtraBold = 800,

    /// <summary>900.</summary>
    Black = 900,

    /// <summary>1000.</summary>
    ExtraBlack = 1000,
}
