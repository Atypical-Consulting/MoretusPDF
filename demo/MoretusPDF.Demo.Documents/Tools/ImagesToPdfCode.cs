using System.Globalization;
using System.Text;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>The C# that makes the same PDF as <see cref="ImagesToPdf.Create"/> for the same files and settings.</summary>
public static class ImagesToPdfCode
{
    /// <summary>The program, one page per usable file, in order. Files that cannot be used are not in it, as in the PDF.</summary>
    public static string Build(IReadOnlyList<ImageInput> images, ImagesToPdfOptions options)
    {
        ArgumentNullException.ThrowIfNull(images);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        IReadOnlyList<ImagePage> pages = ImagesToPdf.Plan(images, options);
        StringBuilder code = new();
        code.AppendLine("using MoretusPDF.Fluent;");
        code.AppendLine("using MoretusPDF.Helpers;");
        code.AppendLine("using MoretusPDF.Infrastructure;");
        code.AppendLine();
        code.AppendLine("Document.Create(container =>");
        code.AppendLine("{");
        if (pages.Count == 0)
        {
            code.AppendLine("    // Add an image: each file becomes one container.Page(...) here.");
        }

        for (int index = 0; index < pages.Count; index++)
        {
            ImagePage page = pages[index];
            if (index > 0)
            {
                code.AppendLine();
            }

            AppendPage(code, page, options);
        }

        code.AppendLine("}).GeneratePdf(\"images.pdf\");");
        return code.ToString();
    }

    private static void AppendPage(StringBuilder code, ImagePage item, ImagesToPdfOptions options)
    {
        string file = Literal(item.Image.FileName);
        string margin = options.MarginMillimetres.ToString("0.##", CultureInfo.InvariantCulture);
        code.AppendLine(CultureInfo.InvariantCulture, $"    container.Page(page =>");
        code.AppendLine("    {");
        if (item.Named is null)
        {
            code.AppendLine(CultureInfo.InvariantCulture, $"        page.Size({Number(item.Width)}f, {Number(item.Height)}f); // the image at 96 dpi, plus the margins");
        }
        else
        {
            string orientation = item.Landscape ? ".Landscape()" : string.Empty;
            code.AppendLine(CultureInfo.InvariantCulture, $"        page.Size(PageSizes.{item.Named}{orientation});");
        }

        code.AppendLine(CultureInfo.InvariantCulture, $"        page.Margin({margin}, Unit.Millimetre);");
        if (item.Image.IsSvg)
        {
            code.AppendLine(CultureInfo.InvariantCulture, $"        page.Content().AlignCenter().AlignMiddle().Svg(File.ReadAllText({file})).FitArea();");
        }
        else if (options.Fit == ImagesFit.Fill)
        {
            code.AppendLine(CultureInfo.InvariantCulture, $"        page.Content().Image(File.ReadAllBytes({file})).FitUnproportionally();");
        }
        else
        {
            code.AppendLine(CultureInfo.InvariantCulture, $"        page.Content().AlignCenter().AlignMiddle().Image(File.ReadAllBytes({file})).FitArea();");
        }

        code.AppendLine("    });");
    }

    private static string Number(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Literal(string text) =>
        "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
