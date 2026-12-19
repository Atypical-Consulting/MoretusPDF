using MoretusPDF.Demo.Documents.Fonts;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;

namespace MoretusPDF.Demo.Documents.Tools;

/// <summary>An event registration form, generated with MoretusPDF, to try the form filler on.</summary>
public static class FormSample
{
    /// <summary>The file name of the sample.</summary>
    public const string FileName = "event-registration.pdf";

    /// <summary>The countries of the country combo box.</summary>
    public static IReadOnlyList<string> Countries { get; } = ["Belgium", "France", "Germany", "Luxembourg", "Netherlands"];

    /// <summary>The tickets of the radio group.</summary>
    public static IReadOnlyList<string> Tickets { get; } = ["standard", "student", "vip"];

    /// <summary>The dietary needs of the list box.</summary>
    public static IReadOnlyList<string> Diets { get; } = ["None", "Vegetarian", "Vegan", "Gluten-free", "Halal", "Kosher"];

    /// <summary>
    /// Creates the sample: one A4 page with a name, an e-mail, a multi-line address, a country combo box, a ticket
    /// radio group, a dietary list box, a consent check box and a read-only reference field.
    /// </summary>
    public static byte[] Create() => Document.Create(container => container.Page(page =>
    {
        page.Size(PageSizes.A4);
        page.Margin(50);
        page.DefaultTextStyle(style => style.FontFamily(DemoFonts.Roboto).FontSize(11));
        page.Header().Column(column =>
        {
            column.Item().Text("Antwerp Print Days 2027").FontSize(22).Bold();
            column.Item().PaddingTop(4).Text("Registration form. Fill it in, then save or print it.").FontColor(Colors.Grey.Darken1);
        });
        page.Content().PaddingTop(24).Column(column =>
        {
            column.Spacing(6);
            Label(column, "Reference");
            column.Item().Width(160).TextField("reference").Value("APD-2027-0042").ReadOnly();
            Label(column, "Full name *");
            column.Item().TextField("attendee.name").MaxLength(60).Required().Tooltip("Full name");
            Label(column, "E-mail *");
            column.Item().TextField("attendee.email").MaxLength(80).Required().Tooltip("E-mail address");
            Label(column, "Postal address");
            column.Item().TextField("attendee.address").Multiline().FontSize(10);
            Label(column, "Country");
            column.Item().Width(220).ComboBox("attendee.country", [.. Countries]).Value("Belgium");
            Label(column, "Ticket");
            column.Item().Row(row =>
            {
                row.Spacing(6);
                row.ConstantItem(12).Height(12).RadioButton("ticket", "standard").Selected();
                row.ConstantItem(80).Text("Standard");
                row.ConstantItem(12).Height(12).RadioButton("ticket", "student");
                row.ConstantItem(80).Text("Student");
                row.ConstantItem(12).Height(12).RadioButton("ticket", "vip");
                row.RelativeItem().Text("VIP");
            });
            Label(column, "Dietary needs");
            column.Item().Width(220).ListBox("diet", [.. Diets]).Value("None");
            column.Item().PaddingTop(10).Row(row =>
            {
                row.Spacing(6);
                row.ConstantItem(12).Height(12).CheckBox("consent");
                row.RelativeItem().Text("I agree that my details are kept until the end of the event.");
            });
        });
        page.Footer().AlignCenter().Text("Fields marked * are required.").FontSize(9).FontColor(Colors.Grey.Darken1);
    })).GeneratePdf();

    private static void Label(ColumnDescriptor column, string text) =>
        column.Item().PaddingTop(4).Text(text).FontSize(9).SemiBold().FontColor(Colors.Grey.Darken2);
}
