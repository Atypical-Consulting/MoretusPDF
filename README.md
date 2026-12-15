# MoretusPDF

PDF generation and manipulation for .NET, **MIT licensed, with no commercial licence, revenue threshold or runtime key**.

The library is named after Jan Moretus, the printer who took over Christophe Plantin's workshop in Antwerp.

- **QuestPDF-style fluent API**, limited to a well-defined subset. To port code, replace `QuestPDF.` with `MoretusPDF.` in the `using` directives.
- **Fully managed.** MoretusPDF writes the PDF itself, with no native library, no temporary file and no system font lookup. It runs in read-only Linux containers.
- **Deterministic.** The same input and the same `TimeProvider` produce identical bytes. The system clock is never read, and no random identifier is used.
- **Extractable text.** TrueType fonts are embedded, reduced to the characters used, and carry a ToUnicode map, so accents and `€` extract correctly with PdfPig.
- **Existing PDFs.** MoretusPDF can merge external PDFs, skipping and reporting the unreadable ones. It can also draw a page of another PDF as **vector graphics**, for example under each generated page to fill in an official form.

## Example

```csharp
using MoretusPDF.Drawing;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;

// Once at startup: fonts come from the application, never from the system.
FontManager.RegisterFont(File.OpenRead("Roboto-Regular.ttf"));
FontManager.RegisterFont(File.OpenRead("Roboto-Bold.ttf"));

byte[] pdf = Document.Create(container => container.Page(page =>
{
    page.Size(PageSizes.A4);
    page.Margin(1.5f, Unit.Centimetre);
    page.DefaultTextStyle(x => x.FontSize(9).FontFamily("Roboto"));

    page.Header().Row(row =>
    {
        row.RelativeItem().Text("Passenger manifest").FontSize(16).Bold();
        row.ConstantItem(64).Height(32).Image(logoPng).FitArea();
    });

    page.Content().Table(table =>
    {
        table.ColumnsDefinition(columns =>
        {
            columns.ConstantColumn(30);
            columns.RelativeColumn(3);
            columns.RelativeColumn();
        });

        // Repeated at the top of every page the table spans.
        table.Header(header =>
        {
            header.Cell().Background(Colors.Blue.Darken2).Padding(3).Text("#").FontColor(Colors.White);
            header.Cell().Background(Colors.Blue.Darken2).Padding(3).Text("Passenger").FontColor(Colors.White);
            header.Cell().Background(Colors.Blue.Darken2).Padding(3).Text("Fare").FontColor(Colors.White);
        });

        foreach (Passenger p in passengers)
        {
            table.Cell().BorderBottom(0.5f).Padding(3).Text(p.Number);
            table.Cell().BorderBottom(0.5f).Padding(3).Text(p.Name);
            table.Cell().BorderBottom(0.5f).Padding(3).AlignRight().Text($"{p.Fare:0.00} €");
        }
    });

    page.Footer().AlignCenter().Text(text =>
    {
        text.Span("Page ");
        text.CurrentPageNumber();
        text.Span(" of ");
        text.TotalPages();
    });
}))
.WithMetadata(new DocumentMetadata { Title = "Manifest", TimeProvider = timeProvider })
.GeneratePdf();
```

### Printing over an official form

```csharp
page.Background().PdfPage(formTemplatePdf);   // page 1 of the template, kept as vectors
page.Content().PaddingTop(118).PaddingLeft(48).Text("JEAN DUPONT");
```

### Merging external PDFs

```csharp
MergeResult result = PdfMerger.Merge(generatedPdf,
[
    new MergeGroup(separatorPdf, [chart1, chart2, chart3], Name: "Charts"),
]);
// result.Pdf keeps the metadata of generatedPdf.
// result.Skipped lists the unreadable files (group, position, reason). They never fail the merge.

bool ok = PdfMerger.IsReadable(bytes);   // same filter as Merge
```

`Merge` reads real-world files through PdfPig: object streams, cross-reference streams, incremental updates, and files encrypted with an owner password only. A file that needs a user password, is truncated or damaged, or is not a PDF at all is skipped.

## Supported API

| Area | Members |
|---|---|
| Document | `Document.Create`, `IDocument` (`Compose`, `GetMetadata`), `WithMetadata`, `GeneratePdf()`, `GeneratePdf(Stream)` |
| Page | `Size`, `Margin*`, `PageColor`, `DefaultTextStyle`, `Header`, `Content`, `Footer`, `Background`, `Foreground` |
| Layout | `Column` (`Item`, `Spacing`), `Row` (`RelativeItem`, `ConstantItem`, `Spacing`), `Table` (`ColumnsDefinition`, `RelativeColumn`, `ConstantColumn`, `Header`, `Cell`, `ColumnSpan`), `Layers` (`Layer`, `PrimaryLayer`) |
| Modifiers | `Padding*`, `Border*`, `BorderColor`, `Background`, `AlignLeft/Center/Right/Top/Middle/Bottom`, `Width`, `Height`, `Min/MaxWidth`, `Min/MaxHeight`, `ScaleToFit`, `Element`, `DefaultTextStyle` |
| Text | `Text(string)`, `Text(text => …)` with `Span`, `Line`, `EmptyLine`, `CurrentPageNumber`, `TotalPages`, `AlignLeft/Center/Right`; styles `FontSize`, `FontFamily`, `FontColor`, `Bold`, `Italic`, `LineHeight` |
| Graphics | `Image` (PNG; `FitWidth`, `FitHeight`, `FitArea`, `FitUnproportionally`), `LineHorizontal`, `LineVertical` (`LineColor`), `PdfPage` |
| Existing PDFs | `PdfMerger.Merge`, `PdfMerger.IsReadable` |

### Known limits (deliberate, to be added when a document needs them)

- Text is laid out without kerning or complex shaping. That is fine for Latin, Greek and Cyrillic, but not for Arabic or Indic scripts. There is no fallback font: a character missing from the font prints as an empty box.
- Fonts must be TrueType (`glyf`) files. CFF-based `.otf` files and `.ttc` collections are not supported.
- Images must be non-interlaced PNG. A partially transparent colour is painted opaque, and only a fully transparent one is skipped.
- Tables support `ColumnSpan`, but not `RowSpan` or explicit `Row()`/`Column()` placement.
- `PdfPage` ignores the template's `/Rotate` entry. Templates are expected to be upright.
- `Colors` holds only a subset of the QuestPDF palette. Any `#RRGGBB` string works everywhere.

## Dependencies and licences

| Package | Licence | Used for |
|---|---|---|
| [PdfPig](https://github.com/UglyToad/PdfPig) | Apache-2.0 | Reading existing PDFs (merge, `PdfPage`) |

Test-only:

| Package or asset | Licence |
|---|---|
| xunit.v3 | Apache-2.0 |
| Roboto fonts (`tests/…/Assets/Fonts`) | Apache-2.0 |
| PDF corpus (`tests/…/Assets/Corpus`) | US federal government works, public domain (see the corpus README) |

MoretusPDF itself is released under the [MIT licence](LICENSE).

## Building

```bash
dotnet build
dotnet test --project tests/MoretusPDF.Tests
```

The library targets `net11.0` and `net10.0`. Pushing a `v*.*.*` tag publishes the package to nuget.org through `.github/workflows/publish.yml` (NuGet Trusted Publishing).
