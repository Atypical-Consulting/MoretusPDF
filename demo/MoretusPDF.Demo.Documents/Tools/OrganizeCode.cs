using System.Globalization;
using System.Text;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>The C# that makes the same PDF as <see cref="OrganizePlan.Merge"/>: the <see cref="OrganizePlan.Compile"/> calls, written out.</summary>
public static class OrganizeCode
{
    // The program's own variables: a file named "pdf.pdf" must not take one of them.
    private static readonly string[] Reserved = ["pdf", "pool", "appended"];

    /// <summary>The program for the plan's pages, in order; a placeholder when the plan is empty or missing.</summary>
    /// <param name="plan">The pages as arranged, or null before any file is added.</param>
    /// <param name="outputName">The file the program writes, e.g. "report-organized.pdf".</param>
    public static string Build(OrganizePlan? plan, string outputName)
    {
        ArgumentNullException.ThrowIfNull(outputName);
        StringBuilder code = new();
        code.AppendLine("using MoretusPDF.Operations;");
        code.AppendLine();
        if (plan is null || plan.Pages.Count == 0)
        {
            code.AppendLine("// Add a PDF: this program then takes its pages in the order you arrange them,");
            code.AppendLine("// with PdfMerger, which copies each page whole (links, annotations and form fields stay).");
            return code.ToString();
        }

        OrganizeMerge merge = plan.Compile();
        HashSet<int> used = [merge.BaseSource, .. merge.Appended.Select(run => run.Source)];
        Dictionary<int, string> names = [];
        foreach (int source in used.Order())
        {
            string name = Identifier(plan.Sources[source].FileName);
            for (int n = 2; names.ContainsValue(name) || Reserved.Contains(name); n++)
            {
                name = $"{Identifier(plan.Sources[source].FileName)}{n.ToString(CultureInfo.InvariantCulture)}";
            }

            names[source] = name;
            code.AppendLine(CultureInfo.InvariantCulture, $"byte[] {name} = File.ReadAllBytes({Literal(plan.Sources[source].FileName)});");
        }

        code.AppendLine();
        code.AppendLine(CultureInfo.InvariantCulture, $"// {Describe(plan.Sources[merge.BaseSource].FileName)} is the base: it keeps its bookmarks, named destinations and document information.");
        string groups = "[]";
        if (merge.Appended.Count > 0)
        {
            code.AppendLine("MergeDocument[] appended =");
            code.AppendLine("[");
            foreach (OrganizeRun run in merge.Appended)
            {
                string rotation = run.Rotation == 0 ? string.Empty : $", Rotation: {run.Rotation.ToString(CultureInfo.InvariantCulture)}";
                code.AppendLine(CultureInfo.InvariantCulture, $"    new MergeDocument({names[run.Source]}, PageSelection.Parse(\"{run.Pages}\"){rotation}),");
            }

            code.AppendLine("];");
            groups = "[MergeGroup.From(null, appended)]";
        }

        string baseRotation = merge.BaseRotation == 0 ? string.Empty : $", BaseRotation = {merge.BaseRotation.ToString(CultureInfo.InvariantCulture)}";
        string options = $"new MergeOptions {{ BasePages = PageSelection.Parse(\"{merge.BasePages}\"){baseRotation} }}";
        string result = merge.Order is null ? "pdf" : "pool";
        code.AppendLine(CultureInfo.InvariantCulture, $"byte[] {result} = PdfMerger.Merge({names[merge.BaseSource]}, {groups}, {options}).Pdf;");
        if (merge.Order is not null)
        {
            code.AppendLine();
            code.AppendLine("// A second pass puts the pages in the order you chose.");
            code.AppendLine(CultureInfo.InvariantCulture, $"byte[] pdf = PdfMerger.Merge(pool, [], new MergeOptions {{ BasePages = PageSelection.Parse(\"{merge.Order}\") }}).Pdf;");
        }

        code.AppendLine(CultureInfo.InvariantCulture, $"File.WriteAllBytes({Literal(outputName)}, pdf);");
        return code.ToString();
    }

    private static string Describe(string fileName) => fileName.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);
    /// <summary>
    /// A camelCase C# identifier from a file name: "budget-2027.pdf" gives "budget2027"; a name C# reserves, such as
    /// "new.pdf", gives "newPdf".
    /// </summary>
    private static string Identifier(string fileName)
    {
        StringBuilder name = new();
        bool upper = false;
        foreach (char c in Path.GetFileNameWithoutExtension(fileName))
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                name.Append(name.Length == 0 ? char.ToLowerInvariant(c) : upper ? char.ToUpperInvariant(c) : c);
                upper = false;
            }
            else
            {
                upper = name.Length > 0;
            }
        }

        string identifier = name.ToString();
        return identifier.Length == 0 || char.IsAsciiDigit(identifier[0]) ? $"file{identifier}"
            : Keywords.Contains(identifier) ? $"{identifier}Pdf"
            : identifier;
    }

    /// <summary>The C# keywords no variable may be named after.</summary>
    private static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const",
        "continue", "decimal", "default", "delegate", "do", "double", "else", "enum", "event", "explicit", "extern",
        "false", "finally", "fixed", "float", "for", "foreach", "goto", "if", "implicit", "in", "int", "interface",
        "internal", "is", "lock", "long", "namespace", "new", "null", "object", "operator", "out", "override", "params",
        "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof",
        "stackalloc", "static", "string", "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong",
        "unchecked", "unsafe", "ushort", "using", "virtual", "void", "volatile", "while",
    };

    private static string Literal(string text) =>
        "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal)
            .Replace("\r", "\\r", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal) + "\"";
}
