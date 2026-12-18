using System.Text;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Demo.Documents.Samples;

/// <summary>
/// A logo and two charts written as SVG markup and drawn with Svg(markup): they become PDF vector paths, not
/// pictures, so they stay sharp at any zoom and weigh almost nothing. Text stays in MoretusPDF (SVG &lt;text&gt; is not
/// drawn), which also keeps it selectable and searchable.
/// </summary>
public sealed class SvgVectorsSample : ISample
{
    public string Id => "svg-vectors";

    public string Title => "SVG drawn as vectors";

    public string Description => "A logo, a bar chart and a line chart built as SVG markup in C# and drawn as PDF vectors. Zoom in as far as you like.";

    public string Feature => "Svg(markup) · vector graphics";

    private static readonly string[] Months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    // Pages generated per month by a fictitious team.
    private static readonly int[] PagesPerMonth = [1200, 1350, 1600, 1500, 1800, 2100, 1900, 1700, 2300, 2600, 2900, 3400];

    // Approximate mean temperature per month in Antwerp, in °C.
    private static readonly double[] Temperatures = [3.6, 4.0, 6.9, 10.0, 13.6, 16.5, 18.6, 18.2, 15.1, 11.2, 7.0, 4.1];

    private const string Logo =
        """
        <svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 48 48" width="48" height="48">
          <rect width="48" height="48" rx="10" fill="#0F4C5C"/>
          <path d="M11 31 A14 14 0 0 0 37 31" fill="none" stroke="#F2C14E" stroke-width="2.5" stroke-linecap="round"/>
          <path d="M24 14 L14 38 M24 14 L34 38" fill="none" stroke="#FFFFFF" stroke-width="3.5" stroke-linecap="round"/>
          <circle cx="24" cy="12" r="4.5" fill="#F2C14E"/>
        </svg>
        """;

    public IDocument Create() =>
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(2, Unit.Centimetre);
            page.DefaultTextStyle(style => style.FontSize(10).FontFamily("Roboto"));

            page.Content().Column(column =>
            {
                column.Spacing(10);
                column.Item().Row(row =>
                {
                    row.ConstantItem(64).Height(64).Svg(Logo).FitArea();
                    row.RelativeItem().PaddingLeft(14).AlignMiddle().Column(title =>
                    {
                        title.Item().Text("Vectors, not pictures").FontSize(24).Bold().FontColor("#0F4C5C");
                        title.Item().Text("Zoom in: everything on this page stays crisp, because it is drawn as paths.").FontColor(Colors.Grey.Darken1);
                    });
                });

                column.Item().PaddingTop(16).Text("Pages generated per month").FontSize(14).SemiBold();
                column.Item().Svg(BarChart()).FitWidth();
                column.Item().Element(MonthLabels);
                column.Item().Text("Gridlines every 1,000 pages. Figures are made up for the demo.").FontSize(8).FontColor(Colors.Grey.Medium);

                column.Item().PaddingTop(16).Text("Mean temperature in Antwerp").FontSize(14).SemiBold();
                column.Item().Svg(LineChart()).FitWidth();
                column.Item().Element(MonthLabels);
                column.Item().Text("Gridlines every 5 °C, approximate monthly means.").FontSize(8).FontColor(Colors.Grey.Medium);
            });
        }))
        .WithMetadata(new DocumentMetadata { Title = "Vectors, not pictures", Creator = "MoretusPDF Studio" });

    private static void MonthLabels(IContainer container) => container.Row(row =>
    {
        foreach (string month in Months)
        {
            row.RelativeItem().AlignCenter().Text(month).FontSize(8).FontColor(Colors.Grey.Darken1);
        }
    });

    // 12 slots of 40 units over a 480 × 200 canvas; 3,500 pages fill the height.
    private static string BarChart()
    {
        StringBuilder svg = new("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 480 200" width="480" height="200">""");
        for (int gridline = 1000; gridline <= 3000; gridline += 1000)
        {
            double y = 200 - gridline / 3500.0 * 200;
            svg.Append(FormattableString.Invariant($"""<path d="M0 {y:0.##} H480" stroke="#D1D5DB" stroke-width="1" stroke-dasharray="4 4"/>"""));
        }

        for (int i = 0; i < PagesPerMonth.Length; i++)
        {
            double height = PagesPerMonth[i] / 3500.0 * 200;
            string fill = i == PagesPerMonth.Length - 1 ? "#F2C14E" : "#0F4C5C";
            svg.Append(FormattableString.Invariant(
                $"""<rect x="{i * 40 + 8}" y="{200 - height:0.##}" width="24" height="{height:0.##}" rx="3" fill="{fill}"/>"""));
        }

        svg.Append("""<path d="M0 199.5 H480" stroke="#6B7280" stroke-width="1"/></svg>""");
        return svg.ToString();
    }

    // Same slots as the bar chart; 0 to 20 °C over 160 units of height.
    private static string LineChart()
    {
        StringBuilder svg = new("""<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 480 160" width="480" height="160">""");
        for (int gridline = 5; gridline <= 15; gridline += 5)
        {
            svg.Append(FormattableString.Invariant($"""<path d="M0 {160 - gridline * 8} H480" stroke="#D1D5DB" stroke-width="1" stroke-dasharray="4 4"/>"""));
        }

        StringBuilder line = new();
        for (int i = 0; i < Temperatures.Length; i++)
        {
            line.Append(FormattableString.Invariant($"{(i == 0 ? "M" : " L")}{i * 40 + 20} {160 - Temperatures[i] * 8:0.##}"));
        }

        svg.Append(FormattableString.Invariant($"""<path d="{line} L460 160 L20 160 Z" fill="#F2C14E" fill-opacity="0.25"/>"""));
        svg.Append(FormattableString.Invariant($"""<path d="{line}" fill="none" stroke="#0F4C5C" stroke-width="2.5" stroke-linejoin="round"/>"""));
        for (int i = 0; i < Temperatures.Length; i++)
        {
            svg.Append(FormattableString.Invariant(
                $"""<circle cx="{i * 40 + 20}" cy="{160 - Temperatures[i] * 8:0.##}" r="3.5" fill="#FFFFFF" stroke="#0F4C5C" stroke-width="2"/>"""));
        }

        svg.Append("""<path d="M0 159.5 H480" stroke="#6B7280" stroke-width="1"/></svg>""");
        return svg.ToString();
    }
}
