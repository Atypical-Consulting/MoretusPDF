namespace MoretusPDF.Pdf;

/// <summary>
/// Optional content (layers) gathered from the documents of a merge, written back as one
/// /OCProperties so a layer hidden by default in its source stays hidden in the result.
/// Entries are already-written PDF tokens (references to the copied objects), in input order.
/// </summary>
internal sealed class OptionalContent
{
    /// <summary>Every optional content group (/OCGs).</summary>
    public List<string> Groups { get; } = [];

    /// <summary>Groups hidden by the default configuration.</summary>
    public List<string> Off { get; } = [];

    /// <summary>Items of the default configuration's /Order (layer panel).</summary>
    public List<string> Order { get; } = [];

    /// <summary>Items of the default configuration's /AS (automatic print/view/export states).</summary>
    public List<string> AutoStates { get; } = [];

    /// <summary>Items of the default configuration's /RBGroups.</summary>
    public List<string> RadioGroups { get; } = [];

    /// <summary>Items of the default configuration's /Locked.</summary>
    public List<string> Locked { get; } = [];

    public void Append(OptionalContent other)
    {
        Groups.AddRange(other.Groups);
        Off.AddRange(other.Off);
        Order.AddRange(other.Order);
        AutoStates.AddRange(other.AutoStates);
        RadioGroups.AddRange(other.RadioGroups);
        Locked.AddRange(other.Locked);
    }

    /// <summary>The catalog entry, or an empty string when no document has layers.</summary>
    public string CatalogEntry()
    {
        if (Groups.Count == 0)
        {
            return string.Empty;
        }

        string configuration = $"/BaseState /ON{Entry("OFF", Off)}{Entry("Order", Order)}{Entry("AS", AutoStates)}{Entry("RBGroups", RadioGroups)}{Entry("Locked", Locked)}";
        return $" /OCProperties << /OCGs [{string.Join(' ', Groups)}] /D << {configuration} >> >>";

        static string Entry(string key, List<string> items) => items.Count == 0 ? string.Empty : $" /{key} [{string.Join(' ', items)}]";
    }
}
