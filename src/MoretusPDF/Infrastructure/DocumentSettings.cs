namespace MoretusPDF.Infrastructure;

/// <summary>
/// Generation settings, returned by <see cref="IDocument.GetSettings"/>. It exists so that QuestPDF documents
/// (<c>GetSettings() =&gt; DocumentSettings.Default</c>) compile unchanged; MoretusPDF has no setting to tune yet:
/// streams are always compressed the same way, images keep their original data, and output is never PDF/A.
/// </summary>
public sealed class DocumentSettings
{
    /// <summary>A new instance with default values.</summary>
    public static DocumentSettings Default => new();
}

/// <summary>QuestPDF licence types. MoretusPDF is MIT licensed: the value is accepted and ignored.</summary>
public enum LicenseType
{
    /// <summary>QuestPDF Community licence.</summary>
    Community,

    /// <summary>QuestPDF Professional licence.</summary>
    Professional,

    /// <summary>QuestPDF Enterprise licence.</summary>
    Enterprise,
}
