![MoretusPDF banner](https://raw.githubusercontent.com/Atypical-Consulting/MoretusPDF/main/.github/banner.png)

# MoretusPDF

PDF generation and manipulation for .NET, **MIT licensed, with no commercial licence, revenue threshold or runtime key**.

The library is named after Jan Moretus, the printer who took over Christophe Plantin's workshop in Antwerp.

**Live demo: [MoretusPDF Studio](https://atypical-consulting.github.io/MoretusPDF/)**, an invoice generator, a PDF merger and a gallery of samples. It runs MoretusPDF in your browser with Blazor WebAssembly, so nothing is uploaded.

- **QuestPDF-style fluent API.** To port code, replace `QuestPDF.` with `MoretusPDF.` in the `using` directives. [docs/porting-from-questpdf.md](https://github.com/Atypical-Consulting/MoretusPDF/blob/main/docs/porting-from-questpdf.md) lists what maps one to one, what behaves differently and what does not exist.
- **Fully managed.** MoretusPDF writes the PDF itself, with no native library, no temporary file and no system font lookup. It runs in read-only Linux containers. The only dependency is PdfPig, used to read existing PDFs.
- **Deterministic.** The same input and the same `TimeProvider` produce identical bytes. The system clock is never read, no random identifier is used, and resource names (fonts, images, opacity states) are assigned in a fixed order.
- **Real typography.** TrueType and CFF (`.otf`) fonts and font collections (`.ttc`/`.otc`), per-character font fallback, GPOS and `kern` kerning, CSS font-weight matching, justified text, hyperlinks. Fonts are embedded as subsets with a ToUnicode map, so accents and `€` extract correctly, and characters a font draws with one glyph (a space and a no-break space, `-` and U+2011, `µ` and `μ`) each extract as themselves.
- **Images.** PNG (every colour type and bit depth, interlaced, 16-bit) and JPEG (embedded unchanged), shared and deduplicated by content. `#AARRGGBB` colours are drawn with real transparency.
- **SVG as vectors.** Logos, icons and charts in SVG are drawn as PDF paths, not rasterised: paths, basic shapes, strokes, gradients, patterns, transforms, `use`, clip paths, `<text>`/`<tspan>` (with the registered fonts) and `<style>` sheets. Each drawing is written once per document, however many pages show it.
- **Existing PDFs.** Merge external PDFs (keeping bookmarks, layers and named destinations), skipping and reporting unreadable ones, or draw a page of another PDF as **vector graphics**, for example under each generated page to fill in an official form.
- **Form fields.** Add text fields, check boxes, radio buttons, combo boxes and list boxes to a generated document, and fill (or flatten) the fields of an existing PDF form through an incremental update that keeps the original bytes.
- **Verified.** Every PDF the test suite generates goes through PdfPig in strict mode, a byte-level structure check and, in CI, `qpdf --check`. Pages are compared with rendered goldens, and seeded fuzzers generate thousands of random layouts and merges.

## Example

```csharp
using MoretusPDF.Drawing;
using MoretusPDF.Fluent;
using MoretusPDF.Helpers;
using MoretusPDF.Infrastructure;

// Once at startup: fonts come from the application, never from the system.
FontManager.RegisterFont(File.OpenRead("Roboto-Regular.ttf"));
FontManager.RegisterFont(File.OpenRead("Roboto-Bold.ttf"));
FontManager.RegisterFont(File.OpenRead("DejaVuSans.ttf"));   // fallback for characters Roboto lacks

Image logo = Image.FromFile("logo.png");   // decoded once, reusable, thread-safe

byte[] pdf = Document.Create(container => container.Page(page =>
{
    page.Size(PageSizes.A4);
    page.Margin(1.5f, Unit.Centimetre);
    page.DefaultTextStyle(x => x.FontSize(9).FontFamily("Roboto", "DejaVu Sans"));

    page.Header().Row(row =>
    {
        row.RelativeItem().Text("Passenger manifest").FontSize(16).Bold();
        row.ConstantItem(64).Height(32).Image(logo).FitArea();
    });

    page.Content().Column(column =>
    {
        column.Item().PaddingBottom(8).Text(text =>
        {
            text.Justify();
            text.ParagraphFirstLineIndentation(12);
            text.Span("Boarding closes 20 minutes before departure. Details on ");
            text.Hyperlink("our website", "https://example.org/boarding").Underline().FontColor(Colors.Blue.Darken2);
            text.Span(".");
        });

        column.Item().Table(table =>
        {
            table.ColumnsDefinition(columns =>
            {
                columns.ConstantColumn(30);
                columns.RelativeColumn(3);
                columns.RelativeColumn();
            });

            // Repeated at the top and bottom of every page the table spans.
            table.Header(header =>
            {
                header.Cell().Background(Colors.Blue.Darken2).Padding(3).Text("#").FontColor(Colors.White);
                header.Cell().Background(Colors.Blue.Darken2).Padding(3).Text("Passenger").FontColor(Colors.White);
                header.Cell().Background(Colors.Blue.Darken2).Padding(3).Text("Fare").FontColor(Colors.White);
            });
            table.Footer(footer => footer.Cell().ColumnSpan(3).AlignRight().Text("continued").Italic());

            foreach (Passenger p in passengers)
            {
                table.Cell().BorderBottom(0.5f).Padding(3).Text(p.Number);
                table.Cell().BorderBottom(0.5f).Padding(3).Text(p.Name);
                table.Cell().BorderBottom(0.5f).Padding(3).AlignRight().Text($"{p.Fare:0.00} €");
            }
        });
    });

    page.Foreground().AlignCenter().AlignMiddle()
        .Text("DRAFT").FontSize(80).FontColor("#20FF0000");   // 12% opaque red, drawn with transparency

    page.Footer().AlignCenter().Text(text =>
    {
        text.Span("Page ");
        text.CurrentPageNumber();
        text.Span(" of ");
        text.TotalPages().Format(total => total?.ToString("N0"));
    });
}))
.WithMetadata(new DocumentMetadata { Title = "Manifest", TimeProvider = timeProvider })
.GeneratePdf();
```

### Pagination control

```csharp
column.Item().EnsureSpace(120).Text(longText);    // starts on the next page rather than split with less than 120 pt left
column.Item().ShowEntire().Element(Signature);     // never split across pages
column.Item().PageBreak();
row.AutoItem().Text("Label:");                     // as wide as its content
table.Cell().RowSpan(2).Text("Spans two rows");
```

### Printing over an official form

```csharp
page.Background().PdfPage(formTemplatePdf);   // page 1 of the template, kept as vectors, /Rotate honoured
page.Content().PaddingTop(118).PaddingLeft(48).Text("JEAN DUPONT");
```

### Merging external PDFs

```csharp
MergeResult result = PdfMerger.Merge(generatedPdf,
[
    new MergeGroup(separatorPdf, [chart1, chart2, chart3], Name: "Charts"),
]);
// result.Pdf keeps the metadata, bookmarks and layers of generatedPdf, and adds a "Charts" bookmark.
// result.Skipped lists the unreadable files (group, position, reason). They never fail the merge.

bool ok = PdfMerger.IsReadable(bytes, out string? reason);   // same filter as Merge
```

Pages can be chosen, reordered, repeated and rotated, and the information dictionary changed, without losing links or annotations. Form widgets are kept as annotations, but the form itself (`/AcroForm`) is not, so fill or flatten a form with `PdfForm.Fill` before merging it:

```csharp
MergeResult result = PdfMerger.Merge(scanPdf,
[
    MergeGroup.From(null,
    [
        new MergeDocument(annexPdf, PageSelection.Parse("1-3,5,8-")),   // 1-based, "8-" runs to the last page
        new MergeDocument(plansPdf, PageSelection.Of(3, 1, 1), Rotation: 90),
    ]),
],
new MergeOptions
{
    BasePages = PageSelection.Of(2, 1),   // bookmarks and named destinations to page 3+ are dropped
    BaseRotation = 180,                   // added to each page's /Rotate
    Info = new DocumentInfoOverride { Title = "Dossier", Author = "" },   // null keeps, "" removes
});
```

A selected page that a document does not have skips that document with a reason in `result.Skipped` (for the base document, it throws `ArgumentOutOfRangeException`). Links on kept pages that point at a removed page lose their target. `DocumentInfoOverride.ClearAll` drops the whole information dictionary.

`Merge` reads real-world files through PdfPig: object streams, cross-reference streams, incremental updates and files encrypted with an owner password only. It repairs what qpdf and PDFium also repair (a stream `/Length` that is wrong or points to a missing object, a missing trailer) and judges damaged compressed content the way viewers draw it. A file that needs a user password, has a broken page tree, or has no readable content on a page is skipped and reported.

### PDF/A-3b with an attached file

```csharp
byte[] pdf = Document.Create(container => container.Page(page => page.Content().Text("Invoice 2026-042")))
    .WithSettings(new DocumentSettings
    {
        PDFA_Conformance = PDFA_Conformance.PDFA_3B,   // or PDFA_3U; PDFA_2B allows no attachments
        Attachments =
        {
            new()
            {
                Key = "invoice.xml",
                Content = invoiceXml,                  // or FilePath = "invoice.xml"
                MimeType = "text/xml",
                Description = "Invoice data",
                Relationship = DocumentOperation.DocumentAttachmentRelationship.Data,
            },
        },
    })
    .WithMetadata(new DocumentMetadata { Title = "Invoice 2026-042", TimeProvider = timeProvider })
    .GeneratePdf();
// DocumentMetadata.XmpExtension adds custom XMP to a PDF/A document, such as the Factur-X extension schema.

// Attaching to an existing PDF (QuestPDF's route) keeps its own attachments, but the result is not PDF/A:
byte[] withLog = DocumentOperation.FromBinaryData(existingPdf)
    .AddAttachment(new() { FilePath = "build.log", MimeType = "text/plain" })
    .Save();
```

The attachment dates come from the attachment, else from the document's dates, never from the clock or the file system, so the output stays deterministic. Attachments can be combined with [password protection](#password-protection) (not with PDF/A, which forbids encryption): they are encrypted like the rest of the file, and `DocumentOperation.LoadFile(path, password)` keeps the attachments of an encrypted source.

### Password protection

Encrypt a document as it is generated, or encrypt an existing PDF with QuestPDF's `DocumentOperation`:

```csharp
var encryption = new DocumentOperation.Encryption256Bit
{
    UserPassword = Environment.GetEnvironmentVariable("PDF_USER_PASSWORD") ?? "",   // needed to open the file
    OwnerPassword = Environment.GetEnvironmentVariable("PDF_OWNER_PASSWORD") ?? "", // needed to lift the restrictions
    AllowPrinting = false,
    AllowContentExtraction = false,
};

Document.Create(container => { /* ... */ })
    .WithSettings(new DocumentSettings { Encryption = encryption })
    .GeneratePdf("invoice.pdf");

DocumentOperation.LoadFile("report.pdf").Encrypt(encryption).Save("report-protected.pdf");
```

The file is AES-256 encrypted (standard security handler, revision 6), with every string and stream encrypted and the permissions written to `/P`. Salts and IVs are derived from the content and the permissions, with the passwords entering the file key only through the slow revision 6 hash, so the output stays deterministic and the clear salts never shortcut a password guess; set `Randomness = RandomNumberGenerator.Create()` for fresh ones. `PdfMerger.Merge` encrypts its result with `MergeOptions.Encryption` and reads encrypted sources with `MergeDocument.Password` and `MergeOptions.BasePassword`. Encryption cannot be combined with PDF/A, which forbids it. Where the platform has no AES (browser WebAssembly), a managed AES implementation takes over and gives the same bytes; it is table-based, not constant-time.

### Form fields

A field fills the width it is given; its height is one line of its font plus padding unless `Height` sets it. The font comes from the inherited text style:

```csharp
column.Item().TextField("applicant.name").Value("Jane Doe").MaxLength(60).Required();
column.Item().TextField("applicant.address").Multiline().FontSize(10);
column.Item().Row(row =>
{
    row.ConstantItem(12).CheckBox("consent").Checked();
    row.ConstantItem(12).RadioButton("plan", "basic").Selected();
    row.ConstantItem(12).RadioButton("plan", "premium");
});
column.Item().ComboBox("country", ["Belgium", "France", "Netherlands"]).Value("Belgium");
column.Item().Height(48).ListBox("language", ["EN", "FR", "NL"]).Value("FR").ReadOnly();
```

The appearances are always generated, so the values print and PDF/A works without `NeedAppearances`. Read and fill the fields of an existing PDF, a generated one or a third-party form, with `PdfForm` (`MoretusPDF.Operations`):

```csharp
IReadOnlyList<FormField> fields = PdfForm.GetFields(pdf);   // Name, Type, Value, Options, IsReadOnly, IsRequired, IsMultiline, MaxLength, PageNumber
byte[] filled = PdfForm.Fill(pdf, new Dictionary<string, string>
{
    ["applicant.name"] = "Zoë Ñúñez",
    ["consent"] = "Off",
    ["plan"] = "premium",
}, new FormFillOptions { FontFamily = "Roboto" });
```

`Fill` keeps the original file as an exact prefix and appends an incremental update with the new values and appearances; it removes `NeedAppearances` and `/XFA`. Without `FontFamily`, each field draws with its own `/DA` font, which must be a simple font that can encode the value; with it, any character the registered fonts have prints, and the font is embedded in the update. `Flatten = true` draws every visible field into its page and removes the form. Unknown names (all listed), read-only fields, push buttons, signatures and invalid values throw `ArgumentException`; encrypted files, certified files that allow no change, a signed signature field to flatten, and a value the field's font (or the `FontFamily`) cannot draw throw `NotSupportedException`. A field that relied on `NeedAppearances` gets an appearance of the value it holds. A password field shows one asterisk per character, and its value is not stored. Filling the same input twice gives the same bytes.

### Digital signatures

`PdfSigner.Sign` (`MoretusPDF.Operations`) signs any PDF, generated or existing, with a PAdES B-B signature (`/SubFilter /ETSI.CAdES.detached`, SHA-256). It appends an incremental update, so every earlier byte, and every earlier signature, stays valid. `SignatureField` reserves a visible box for the signature in a generated document:

```csharp
byte[] pdf = Document.Create(container => container.Page(page =>
{
    page.Content().Column(column =>
    {
        column.Item().Text("Approved by the board.");
        column.Item().Width(200).Height(60).SignatureField("Approval");
    });
})).GeneratePdf();

// certificate: an X509Certificate2 with its private key (RSA of 2048 bits or more, or ECDSA P-256)
byte[] signed = PdfSigner.Sign(pdf, new SignatureOptions
{
    Certificate = certificate,
    TimeProvider = TimeProvider.System,   // written to /M; the clock is never read otherwise
    FieldName = "Approval",               // null: a new, invisible signature field on page 1
    Reason = "Approved",
    Location = "Brussels",
});
```

The signed field shows "Digitally signed by" and the certificate's common name, the date of `/M`, and the reason and location when they are set, drawn with a registered font (`FontFamily`, else the default text font) that is embedded in the update, so a PDF/A-2b document stays PDF/A-2b. The CMS carries the `content-type`, `message-digest` and `signing-certificate-v2` signed attributes and no `signing-time`: the claimed time is the dictionary's `/M`, taken from the caller's `TimeProvider`. `AdditionalCertificates` adds intermediate certificates to the CMS. With RSA, the same input, certificate, options and time give the same bytes; with ECDSA, .NET draws a random nonce, so only the bytes inside `/Contents` differ from one run to the next. A missing certificate, private key or `TimeProvider`, or a `FieldName` that names no empty signature field, throws `ArgumentException`; an unsupported key, an encrypted file or a certified file that allows no change throws `NotSupportedException`. Signing needs `RSA`, `ECDsa` and `X509Certificate2`, which .NET does not support in the browser: `Sign` is marked `[UnsupportedOSPlatform("browser")]`.

## Supported API

| Area | Members |
|---|---|
| Document | `Document.Create`, `IDocument` (`Compose`, `GetMetadata`, `GetSettings`), `WithMetadata`, `WithSettings`, `GeneratePdf()`, `GeneratePdf(Stream)`, `GeneratePdf(string path)`; `DocumentMetadata` (title, author, subject, keywords, creator, producer, dates, `TimeProvider`) |
| Page | `Size`, `Margin*`, `PageColor`, `DefaultTextStyle`, `Header`, `Content`, `Footer`, `Background`, `Foreground` |
| Layout | `Column` (`Item`, `Spacing`); `Row` (`RelativeItem`, `ConstantItem`, `AutoItem`, `Spacing`); `Table` (`ColumnsDefinition`, `RelativeColumn`, `ConstantColumn`, `Header`, `Footer`, `Cell`, `ColumnSpan`, `RowSpan`, `Row(n)`/`Column(n)` placement, `ExtendLastCellsToTableBottom`); `Layers` (`Layer`, `PrimaryLayer`); `Grid`; `Decoration` (`Before`, `Content`, `After`); `Inlined`; `MultiColumn` (`Content`, `Spacer`, `BalanceHeight`); `IComponent` with `Component(...)` |
| Pagination | `PageBreak`, `EnsureSpace`, `ShowEntire`, `ShowOnce`, `SkipOnce`, `ShowIf` |
| Modifiers | `Padding*`, `Border*`, `Border(width, color)`, `BorderColor`, `Background`, `AlignLeft/Center/Right/Top/Middle/Bottom`, `Width`, `Height`, `Min/MaxWidth`, `Min/MaxHeight`, `Extend`, `ExtendHorizontal`, `ExtendVertical`, `Unconstrained`, `AspectRatio`, `ScaleToFit`, `Element`, `DefaultTextStyle`, `Hyperlink(url)` |
| Transforms | `Rotate(angle)`, `RotateLeft`/`RotateLayoutCounterclockwise`, `RotateRight`/`RotateLayoutClockwise`, `Scale`, `ScaleHorizontal`, `ScaleVertical`, `FlipHorizontal`, `FlipVertical`, `TranslateX`/`OffsetX`, `TranslateY`/`OffsetY` (both the QuestPDF 2024.x and the 2026.x name) |
| Text | `Text(string)`, `Text(text => …)` with `Span`, `Line`, `EmptyLine`, `Hyperlink(label, url)`, `CurrentPageNumber()`/`TotalPages()` with `Format(n => …)`; `AlignLeft/Center/Right`, `Justify`, `ParagraphSpacing`, `ParagraphFirstLineIndentation` |
| Text styles | `FontSize`, `FontFamily(params string[])` (fallback list), `FontColor`, `Weight` and `Thin` … `ExtraBlack`, `Bold`, `Italic`, `LineHeight`, `Underline`, `Strikethrough`, `BackgroundColor`, `LetterSpacing`, `Superscript`, `Subscript`, `NormalPosition`; `TextStyle` has value equality |
| Line breaking | spaces, after `-` and U+2010 inside a word, soft hyphens (U+00AD, hyphen shown only at a break), zero-width spaces (U+200B); no-break spaces (U+00A0, U+2007, U+202F) never break; a hyphen-minus never breaks before a digit (UAX #14 LB25); a word wider than the line is cut between glyphs |
| Fonts | `FontManager.RegisterFont(Stream)`/`RegisterFontFromStream`, `RegisterFontFromFile`, `RegisterFontFromBinaryData`, `RegisterFontWithCustomName`; TrueType, CFF `.otf`, `.ttc`/`.otc` collections; GPOS pair and legacy `kern` kerning |
| Graphics | `Image(byte[] \| Stream \| string path \| Image)` with `FitWidth`, `FitHeight`, `FitArea`, `FitUnproportionally` (`UseOriginalImage`, `WithRasterDpi`, `WithCompressionQuality` accepted for compatibility); shared `Image.FromBinaryData/FromFile/FromStream`; `LineHorizontal`, `LineVertical` (`LineColor`); `PdfPage`; `Svg(string markup or path \| SvgImage)` with `FitWidth`, `FitHeight`, `FitArea`, shared `SvgImage.FromFile/FromText` |
| Colours | `Colors` (full Material palette), `Color` (`FromRGB`, `FromARGB`, `FromHex`, `WithAlpha`); every colour parameter takes `#RGB`, `#ARGB`, `#RRGGBB` or `#AARRGGBB` |
| Helpers | `PageSizes` (A, B, C series, envelopes, US and ARCH sizes), `PageSize.Landscape()`/`Portrait()`, `Unit`, `Fonts` (family name constants; the family must still be registered) |
| Encryption | `DocumentSettings.Encryption`, `DocumentOperation.LoadFile`/`FromBinaryData` (with a password for encrypted sources), `Encrypt(new DocumentOperation.Encryption256Bit { UserPassword, OwnerPassword, Allow* })`, `Save(path)`/`Save()`; AES-256 (revision 6), deterministic unless `Randomness` is set |
| Existing PDFs | `PdfMerger.Merge` (with `MergeOptions`: `BasePages`, `BaseRotation`, `Info`, `Encryption`, `BasePassword`; `MergeDocument.Password`), `PdfMerger.IsReadable`, `MergeGroup.From`, `MergeDocument`, `PageSelection.Of`/`Parse`, `DocumentInfoOverride`; `PdfForm.GetFields`, `PdfForm.Fill` with `FormFillOptions` (`FontFamily`, `Flatten`), `FormField`, `FormFieldType` (MoretusPDF only) |
| Forms | `TextField(name)` (`Value`, `Multiline`, `MaxLength`, `AlignLeft`/`AlignCenter`/`AlignRight`), `CheckBox(name)` (`Checked`, `ExportValue`), `RadioButton(group, value)` (`Selected`), `ComboBox(name, options)` (`Value`, `Editable`), `ListBox(name, options)` (`Value`); all with `ReadOnly`, `Required`, `Tooltip`, `FontSize`, `FontColor` (MoretusPDF only) |
| Signatures | `SignatureField(name)` (`ReadOnly`, `Required`, `Tooltip`); `PdfSigner.Sign(pdf, SignatureOptions)` with `Certificate`, `TimeProvider`, `FieldName`, `Reason`, `Location`, `ContactInfo`, `AdditionalCertificates`, `FontFamily`; PAdES B-B, RSA (2048 bits or more) or ECDSA P-256 with SHA-256 (MoretusPDF only) |
| PDF/A and attachments | `DocumentSettings.PDFA_Conformance` (`PDFA_2B`, `PDFA_3B`, `PDFA_3U`); `DocumentSettings.Attachments` and `DocumentMetadata.XmpExtension` (MoretusPDF only); `DocumentOperation.LoadFile`/`FromBinaryData`, `AddAttachment`, `Save(path)`/`Save()`; `DocumentOperation.DocumentAttachment` (`FilePath` or `Content`, `Key`, `AttachmentName`, `MimeType`, `Description`, dates, `Relationship`, `Replace`) and `DocumentAttachmentRelationship` |
| Compatibility | `Settings` (accepted and ignored, except `CheckIfAllTextGlyphsAreAvailable`/`ThrowOnMissingTextGlyphs`; `UseEnvironmentFonts`/`UseSystemFonts`, `EnableDebugging`/`EnableDetailedLayoutErrors`), `LicenseType`, `DocumentSettings.Default`; `DocumentLayoutException`, `DocumentComposeException` and `DocumentDrawingException` in `MoretusPDF.Drawing.Exceptions` |

Text is kerned the same way when it is measured and when it is drawn, so justified lines end exactly at the edge. A paragraph split over pages resumes at the exact character where it stopped and is laid out in linear time, however long it is. Links are written as `/Link` annotations with `/URI` actions on every page and line where the content appears, and follow translated, rotated, scaled and flipped content, whether `Hyperlink` is set inside or outside the transform.

## Demo app

[MoretusPDF Studio](https://atypical-consulting.github.io/MoretusPDF/) lives in [`demo/`](https://github.com/Atypical-Consulting/MoretusPDF/tree/main/demo). It is a Blazor WebAssembly app styled with [DaisyBlazor](https://github.com/phmatray/daisyblazor), and it generates and merges PDFs in the browser with no server. Its tools include:

- **Invoice**: a form with a live preview, EN/FR/NL labels, a VAT breakdown, an SVG or PNG/JPEG logo, a PDF/A-2b option and a Factur-X (EN 16931, BASIC profile) option. The draft is kept in the browser's local storage and can be exported and imported as JSON.
- **Merge**: combine PDFs into one, with a bookmark per file and an optional cover page. Unreadable files are listed with their reason instead of breaking the merge.
- **Fill PDF forms**: list the fields of a dropped PDF form or of a sample registration form, fill them (text, check boxes, radio buttons, lists) and download the result, filled or flattened. Typed characters outside Latin-1 render, because the demo's font is embedded in the update.
- **Digital signatures**: check the PAdES signatures of a dropped PDF, or of a sample signed offline with a self-signed certificate: the SHA-256 digest over the signed ranges, and the signature value with Web Crypto. The certificate chain and revocation are not checked, and nothing is signed in the browser; the page shows the C# to sign on a server.
- **Protect**: add an open password, an owner password and restrictions (printing, copying, comments, forms, editing, pages) to a PDF with AES-256. The file is encrypted in the browser, and the C# panel reads the passwords from environment variables instead of showing them.
- **Gallery**: samples for sections and a table of contents, `MultiColumn`, `Grid` and `Decoration`, SVG, PDF/A-2b and typography, each with its C# source.

Each tool reports the generation time, size, page count and SHA-256 prefix of the PDF. The demo references `src/MoretusPDF` directly, so it always shows the current `main`. It has its own solution, so it is not part of the library's build:

```bash
dotnet run --project demo/MoretusPDF.Demo                # then open the URL it prints
dotnet test --solution demo/MoretusPDF.Demo.slnx
```

The first build downloads the standalone Tailwind CLI that DaisyBlazor uses to compile the CSS. Node is not needed. `.github/workflows/demo.yml` builds, tests and publishes the app on pull requests, and deploys it to GitHub Pages from `main`.
`demo/docs/verify/verify.js` drives the published app with Playwright under `/MoretusPDF/` and takes the screenshots in `demo/docs/screenshots`.

The interface is in English, French (`/fr/...`) and Dutch (`/nl/...`). The texts are resource files under `demo/MoretusPDF.Demo/Resources/`, one per component with a `.fr` and a `.nl` file next to it, and the route texts are in `Site/Site.targets` (English) and `Site/Site.i18n.targets` (French and Dutch).

### Adding a tool

A new tool needs these steps, in all three languages:

1. An entry in `ToolCatalog` (`demo/MoretusPDF.Demo/Services/ToolCatalog.cs`), and its texts in `Resources/Services/ToolCatalog.resx`, `ToolCatalog.fr.resx` and `ToolCatalog.nl.resx` under the tool's key (its id in PascalCase): `Key.Title`, `Key.Description`, `Key.Action` and `Key.Keywords`.
2. Its page in `Pages/`, with `@page "/x"`, `@page "/fr/x"` and `@page "/nl/x"`, `@inject IStringLocalizer<Page> L`, and its texts in `Resources/Pages/Page.resx`, `Page.fr.resx` and `Page.nl.resx`. If a translation is meant to stay the same as the English (a product name, a file format), mark it with the comment `keep`.
3. Its route in `Site/Site.targets` (a `SiteRoute` with its title, description, heading and lead), its `SiteRouteText` items `fr:/x` and `nl:/x` in `Site/Site.i18n.targets`, and a property in `Site/SiteRoutes.cs` for the page's `SiteHead`.
4. Its icon, as a case in `Components/UiIcon.razor`.
5. Run the demo tests. `ToolCatalogTests`, `SiteRoutesTests` and `ResourceCompletenessTests` fail if any of these is missing.

## Performance

On an Apple M1 Max with .NET 10, MoretusPDF generates the same report and invoice documents as QuestPDF 2026.9.2 in comparable time: faster on the larger documents, slower on a 5-page report. Being fully managed, it allocates more managed memory; QuestPDF's native memory is not counted. The benchmark, its method and its limits are in [benchmarks/MoretusPDF.Benchmarks](https://github.com/Atypical-Consulting/MoretusPDF/tree/main/benchmarks/MoretusPDF.Benchmarks).

## Known limits

Text:
- No complex shaping (GSUB ligatures, Arabic, Indic scripts) and no right-to-left text. Kerning applies within one span and one font: a word split across two spans, or across a primary and a fallback font, is not kerned at the join.
- No automatic hyphenation: words break only at spaces, hyphens, soft hyphens and zero-width spaces. Line breaking follows that subset of UAX #14; other classes (CJK ideographs, closing punctuation) get no special treatment.
- The space where a line breaks is not drawn, so simple text extraction (PdfPig `page.Text`) joins the last word of one line to the first word of the next. Letter positions are correct.
- Superscript and subscript use fixed proportions (0.65 of the size, 0.33 rise, 0.14 drop), not the font's OS/2 values.
- A character found in no registered font prints as the primary font's `.notdef` glyph (an empty box), or fails the generation with `DocumentDrawingException` when `Settings.CheckIfAllTextGlyphsAreAvailable` is on. System fonts are never used.
- A single glyph wider than its box (for example in a very narrow column, or after a first-line indentation wider than the column) cannot be placed: the document fails with `DocumentLayoutException`, as QuestPDF does.

Images:
- PNG and JPEG only; GIF, WebP, BMP, TIFF, AVIF/HEIF and SVG throw `NotSupportedException` (draw SVG with `Svg(...)` instead), and damaged files throw `InvalidDataException`. Images are at most 30 000 px per side.
- PNG gamma, iCCP and sRGB chunks are ignored, and palette PNGs are expanded to RGB. An Adobe APP14 marker placed after the JPEG frame header is not seen.
- Images are never resampled or re-encoded, so `WithRasterDpi` and `WithCompressionQuality` only validate their argument.

SVG:
- No filters, masks, markers, embedded `<image>`, scripts or animation: each throws `NotSupportedException` naming the feature. Clip paths must use `userSpaceOnUse` units. A clip path whose children could cancel each other (paths, polylines, polygons, mirrored shapes, even-odd children) clips through an alpha soft mask, which makes the page use transparency.
- `linearGradient` and `radialGradient` used as `fill` or `stroke` become PDF shading patterns, with their stops, units, `gradientTransform` and `href` inheritance and `spreadMethod` (`pad`, `reflect` and `repeat`; a reflected or repeated gradient is laid out over the area its shape paints, and one that would need more than 100 000 stops there throws `InvalidDataException`). Stop opacities that vary across a gradient draw through a luminosity soft mask, which makes the page use transparency. A gradient with one stop, no length or no radius paints its last colour. `pattern` becomes a PDF tiling pattern, with its units, `viewBox`, `patternTransform` and `href` inheritance; its content is drawn once per tile size.
- A `url(#id)` paint that names no gradient or pattern (a missing id, another element, another file) paints its fallback colour (`url(#id) red`), or nothing without one. A gradient without stops, a pattern without width or height, or bounding box units on a shape without width or height (a straight line) also paint nothing.
- `<text>` and `<tspan>` draw with MoretusPDF's registered fonts only (never system fonts), through the same text engine as `Text()`: font fallback, kerning, subsetting, ToUnicode, and the .notdef rule, so a character no registered font has is refused in PDF/A and by `Settings.CheckIfAllTextGlyphsAreAvailable`. Text is shaped when the SVG is parsed, with the fonts registered at that moment. Supported: `x`, `y`, `dx`, `dy` (lists included), `text-anchor`, `font-family`, `font-size`, `font-weight`, `font-style` (a missing bold or italic face is synthesised), `letter-spacing`, `xml:space`, and `fill`/`stroke` with colours, gradients and patterns (bounding box units fit the whole text element). `<textPath>`, `rotate`, `textLength`, `text-decoration`, baselines other than alphabetic, vertical or right-to-left text, SVG 2 wrapped text (`inline-size`, `shape-inside`, `white-space`) and the `font` shorthand throw `NotSupportedException`; `<text>` inside a `<clipPath>` too. Text properties are checked only where text is drawn, so an SVG without text never fails over them.
- `<style>` sheets (`text/css`) apply element, class and id selectors and their combinations (`rect.a#b`), in comma-separated lists, with the CSS cascade: presentation attributes, then rules by specificity and source order, then the `style` attribute, then `!important` rules and `!important` inline declarations. Combinators, attribute selectors, pseudo-classes, `*`, at-rules (`@media`, `@import`, `@font-face`), other `type` or `media` values and geometry properties (`width`, `x`, `d`, `dx`, ...) throw `NotSupportedException` naming the selector or feature.
- `opacity` on a group composites the group as one transparency group; on a single shape it multiplies into the fill and the stroke, which are composited separately (unless the shape is clipped through a soft mask, which groups it).
- A DOCTYPE is skipped, never processed. Hostile input (an entity reference, a reference to another file, a `use` cycle, nesting deeper than 256 elements or 512 elements and `use` references, more than 10 000 shapes or 10 000 transparency groups, soft masks and patterns, more than 100 000 gradient stops, more than 100 000 text characters, a style sheet with more than 10 000 selectors or 1 000 000 selector comparisons, an `href` loop between gradients or patterns, a pattern that paints with itself, a pattern that would paint more than 1 000 000 tiles over one shape) throws `InvalidDataException`, naming the element as `(in <rect id="logo">)`. Errors found while reading the XML itself (not well-formed, no root, nesting too deep) give the XML position or element name instead.

Layout and links:
- A link on content rotated by an angle that is not a multiple of 90° is the axis-aligned bounding box of the rotated content (PDF link areas are rectangles).
- Not available: dynamic components, `ClampLines`, `Shrink*`, `StopPaging`, `Canvas`, `Placeholder`.

Existing PDFs:
- A damaged compressed content stream is copied as far as it decodes, the way viewers draw it; a stream that does not decode at all is copied empty when the page's other content streams are readable. A page is skipped only when nothing on it decodes. PdfPig in strict mode may still refuse such a merged page, which lenient readers and viewers show.
- Files that need a user password are skipped unless the password is given (`MergeDocument.Password`, `MergeOptions.BasePassword`).
- The merge result keeps the base document's information dictionary and attachments (embedded files and `/AF`), but not its XMP metadata packet, so it is not PDF/A; the same goes for `DocumentOperation`. Attachments of the appended documents are not kept. Bookmarks and named destinations come from the base document only; links inside an external document are kept and point at its copied pages.
- Rotation is limited to quarter turns added to `/Rotate`; page content, boxes and annotations are never rewritten.
- `PdfMerger` and `DocumentOperation` do not carry `/AcroForm`: the widgets stay as annotations but stop being fields. Fill or flatten a form before merging it.

Forms:
- A character outside Windows-1252 typed into a field in a viewer depends on that viewer's font substitution: the generated form font is WinAnsi. Values set through `PdfForm.Fill` with `FormFillOptions.FontFamily` always render exactly.
- `PdfForm.Fill` sets one value per list box (no multiple selection), and fills no push button or signature field. No JavaScript actions or calculations, no XFA (removed on fill), no comb or rich-text fields; encrypted files are refused (decrypt them first).

Signatures:
- PAdES B-B only: no timestamps (B-T), no long-term validation data (DSS, B-LT, B-LTA) and no certification signatures (`/DocMDP`) or field locks. No external signer (HSM or remote signing) yet.
- RSA of 2048 bits or more (PKCS#1 v1.5) or ECDSA on NIST P-256, with SHA-256 only. ECDSA output differs inside `/Contents` on every run, because .NET draws a random nonce; the rest of the file is identical.
- Not available in the browser (`PdfSigner.Sign` is `[UnsupportedOSPlatform("browser")]`). Encrypted files are refused.
- `PdfMerger`, `DocumentOperation` and the demo's `PageOverlay` rewrite the file, so their output loses every signature.

Output:
- PDF/A-2b, PDF/A-3b and PDF/A-3u (`DocumentSettings.PDFA_Conformance`, deterministic, validated with veraPDF); attachments without PDF/A or with PDF/A-3, not with PDF/A-2b; no other PDF/A level, no PDF/UA, no encryption together with PDF/A, no encryption other than AES-256 (no RC4, AES-128 or certificate security), no images or SVG output; only PDF.

## Dependencies and licences

| Package | Licence | Used for |
|---|---|---|
| [PdfPig](https://github.com/UglyToad/PdfPig) | Apache-2.0 | Reading existing PDFs (merge, `PdfPage`), decoding damaged streams the way viewers do |

Test-only packages (not shipped):

| Package | Licence | Used for |
|---|---|---|
| [xunit.v3](https://github.com/xunit/xunit) | Apache-2.0 | Test framework, on Microsoft.Testing.Platform |
| [PDFtoImage](https://github.com/sungaila/PDFtoImage) | MIT (bundles PDFium, BSD-3-Clause/Apache-2.0, and SkiaSharp, MIT) | Rendering pages for the visual regression goldens |
| [coverlet.MTP](https://github.com/coverlet-coverage/coverlet) | MIT | Code coverage in CI |
| PdfPig | Apache-2.0 | Reading every generated PDF back in the tests |

Benchmark-only packages (`benchmarks/`, not shipped):

| Package | Licence | Used for |
|---|---|---|
| [BenchmarkDotNet](https://github.com/dotnet/BenchmarkDotNet) | MIT | Measuring generation time and allocations |
| [QuestPDF](https://github.com/QuestPDF/QuestPDF) | QuestPDF licence (Community tier used here) | The comparison point; no QuestPDF code is used by the library |

Demo-only packages (`demo/`, not shipped):

| Package | Licence | Used for |
|---|---|---|
| [DaisyBlazor.Components](https://github.com/phmatray/daisyblazor) | MIT | UI components and the Tailwind/daisyUI CSS pipeline of MoretusPDF Studio |
| Microsoft.AspNetCore.Components.WebAssembly | MIT | Blazor WebAssembly runtime |

The demo serves Roboto (Apache-2.0) and Source Sans 3 (SIL OFL 1.1), copied from the test assets with their licences in `demo/MoretusPDF.Demo/wwwroot/fonts`.

Test assets (`tests/MoretusPDF.Tests/Assets`, each folder has a README with provenance):

| Asset | Licence |
|---|---|
| Roboto 2.138 (Regular, Bold, Italic, Light, Medium, Black), unmodified | Apache-2.0 |
| `Roboto-Collection.ttc`, generated from Roboto with fontTools | Apache-2.0 |
| DejaVu Sans 2.37, unmodified | Bitstream Vera licence (DejaVu changes public domain) |
| Source Sans 3 3.052R (CFF `.otf`), unmodified | SIL OFL 1.1 |
| Kerning oracles, generated with HarfBuzz (used as a tool only) from the fonts above | Same as the fonts |
| PNG and JPEG test images, generated by `Images/generate_images.py` | MIT |
| PDF corpus: NASA, NIST and USGS documents | US federal government works, public domain |
| Synthetic PDF corpus, generated by `Corpus/Synthetic/generate.py` | MIT |
| Visual goldens (PNG renderings of MoretusPDF output) | MIT |

MoretusPDF itself is released under the [MIT licence](https://github.com/Atypical-Consulting/MoretusPDF/blob/main/LICENSE). No QuestPDF code is used.

## Building

```bash
dotnet run build.cs                       # lists the targets
dotnet run build.cs -- test pack
dotnet run build.cs -- demo-test          # MoretusPDF Studio
```

The build is [`build.cs`](https://github.com/Atypical-Consulting/MoretusPDF/blob/main/build.cs), written with [Isotope](https://github.com/Atypical-Consulting/Isotope), and CI runs the same targets. It needs the .NET 11 SDK, and the .NET 10 runtime for the `net10.0` tests. `act pull_request -e .github/act/pull_request.json --matrix os:ubuntu-latest` runs the Linux CI jobs locally, once `docker build -t moretuspdf-act .github/act` has built their image.

The library targets `net11.0` and `net10.0`. The suite runs on both. Set `MORETUS_FUZZ_COUNT=5000` to run more fuzz seeds, `MORETUS_FUZZ_SEEDS=12,34` to replay some, and `MORETUS_UPDATE_GOLDENS=1` to rewrite the visual goldens after an intended change. With `qpdf` on `PATH`, every generated PDF also goes through `qpdf --check` (CI requires it). CI fails below 92% line and 79% branch coverage.

Releases are made by release-please: it keeps a release pull request up to date from the Conventional Commits, and merging it tags the version, writes `CHANGELOG.md` and publishes the package to nuget.org through `.github/workflows/publish.yml` (NuGet Trusted Publishing). The decisions behind this setup are in [`docs/adr`](https://github.com/Atypical-Consulting/MoretusPDF/tree/main/docs/adr).
