using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;

namespace MoretusPDF.Demo.Documents.Samples;

/// <summary>
/// A short report whose table of contents links to each chapter and prints the page it starts on.
/// Each chapter is marked with Section("name"); the contents use SectionLink and BeginPageNumberOfSection.
/// </summary>
public sealed class ReportWithTocSample : ISample
{
    public string Id => "report-with-toc";

    public string Title => "Report with a table of contents";

    public string Description => "A four-chapter report on the Plantin press. The contents are clickable and know the page each chapter starts on.";

    public string Feature => "Section · SectionLink · page numbers";

    private static readonly (string Section, string Title, string[] Paragraphs)[] Chapters =
    [
        ("workshop", "Christophe Plantin’s workshop",
        [
            "Christophe Plantin was a French bookbinder who settled in Antwerp around 1549. A few years later, in 1555, he printed his first book, and within two decades his workshop, The Golden Compasses, had become one of the largest printing houses in Europe.",
            "Its most ambitious project was the Polyglot Bible, printed between 1568 and 1572 in eight volumes. Setting Hebrew, Greek, Latin, Aramaic and Syriac on the same page asked for new typefaces, careful proofreaders and a great deal of money.",
        ]),
        ("moretus", "The Moretus family",
        [
            "When Plantin died in 1589, his son-in-law Jan Moretus took over the business. The Moretus family kept it for almost three centuries, printing liturgical books for the Spanish empire and many scholarly works.",
            "Balthasar Moretus, Jan’s son, was a friend of Peter Paul Rubens, who designed title pages for the press. The family also turned the house into a home worthy of its success, with a library, a courtyard and collections of art.",
        ]),
        ("museum", "From workshop to museum",
        [
            "In 1876 the city of Antwerp bought the house with its presses, type, archives and library, and opened it as a museum the following year. Visitors still walk through the type foundry, the proofreaders’ room and the print shop.",
            "The house holds the two oldest surviving printing presses in the world. In 2005 the Plantin-Moretus complex was inscribed on the UNESCO World Heritage List, and its business archives are part of the Memory of the World register.",
        ]),
        ("lessons", "What a printing house teaches software",
        [
            "A sixteenth-century print shop was a pipeline: compositors set type, pressmen printed sheets, proofreaders checked them, binders finished the book. Each step had its own tools and its own checks, and a mistake caught early cost far less than one caught late.",
            "Generating documents in code follows the same logic. Describe the layout once, let the engine compose every page the same way, and check the result automatically. This report was produced that way: run it twice and you get the same bytes.",
        ]),
    ];

    public IDocument Create() =>
        Document.Create(container => container.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.Margin(2.2f, Unit.Centimetre);
            page.DefaultTextStyle(style => style.FontSize(11).FontFamily("Roboto").LineHeight(1.4f));

            page.Header().AlignRight().Text("The Plantin press · a short history").FontSize(8).FontColor(Colors.Grey.Medium);

            page.Content().Column(column =>
            {
                column.Spacing(10);
                column.Item().Text("The Plantin press").FontSize(28).Bold().FontColor(Colors.Blue.Darken3);
                column.Item().Text("A short history of printing in Antwerp").FontSize(14).FontColor(Colors.Grey.Darken1);
                column.Item().PaddingTop(30).Text("Contents").FontSize(16).Bold();

                // Table of contents: each title links to its section; the page number is filled in at the end.
                for (int i = 0; i < Chapters.Length; i++)
                {
                    (string section, string title, _) = Chapters[i];
                    int number = i + 1;
                    column.Item().BorderBottom(0.5f).BorderColor(Colors.Grey.Lighten2).PaddingVertical(4).Row(row =>
                    {
                        row.RelativeItem().Text(text => text.SectionLink($"{number}.  {title}", section).FontColor(Colors.Blue.Darken2));
                        row.AutoItem().Text(text => text.BeginPageNumberOfSection(section));
                    });
                }

                // The chapters: each starts on a new page and is marked as a section.
                for (int i = 0; i < Chapters.Length; i++)
                {
                    (string section, string title, string[] paragraphs) = Chapters[i];
                    column.Item().PageBreak();
                    column.Item().Section(section).Text($"{i + 1}. {title}").FontSize(20).Bold().FontColor(Colors.Blue.Darken3);
                    foreach (string paragraph in paragraphs)
                    {
                        column.Item().Text(paragraph).Justify();
                    }
                }
            });

            page.Footer().AlignCenter().Text(text =>
            {
                text.DefaultTextStyle(style => style.FontSize(9).FontColor(Colors.Grey.Darken1));
                text.CurrentPageNumber();
                text.Span(" / ");
                text.TotalPages();
            });
        }))
        .WithMetadata(new DocumentMetadata { Title = "The Plantin press", Author = "MoretusPDF Studio", Creator = "MoretusPDF Studio" });
}
