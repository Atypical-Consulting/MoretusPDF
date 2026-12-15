# Porting from QuestPDF

MoretusPDF copies the public names, namespaces and call shapes of QuestPDF 2024.x for the subset it supports. Most documents port by replacing `QuestPDF.` with `MoretusPDF.` in the `using` directives. This page lists what maps one to one, what behaves differently, and what does not exist.

The comparison was made against the public API of QuestPDF 2024.10 and 2024.12: the documentation at questpdf.com, plus the member signatures of the published package. No QuestPDF source code was used. MoretusPDF is an independent MIT-licensed implementation. QuestPDF and its licence terms are not involved.

`tests/MoretusPDF.Tests/HelpersPortingTests.cs` is written the way QuestPDF code usually is, with only the usings changed. If a change breaks that file, it breaks ports too.

## Namespace mapping

| QuestPDF | MoretusPDF | Contents |
|---|---|---|
| `QuestPDF.Fluent` | `MoretusPDF.Fluent` | `Document`, descriptors, fluent extension methods, `GeneratePdf` |
| `QuestPDF.Helpers` | `MoretusPDF.Helpers` | `Colors`, `PageSizes` |
| `QuestPDF.Infrastructure` | `MoretusPDF.Infrastructure` | `IDocument`, `IContainer`, `IDocumentContainer`, `DocumentMetadata`, `DocumentSettings`, `TextStyle`, `Unit`, `Color`, `LicenseType`, `PageSize` (see below) |
| `QuestPDF.Drawing` | `MoretusPDF.Drawing` | `FontManager.RegisterFont`, `RegisterFontWithCustomName` |
| `QuestPDF.Settings` | `MoretusPDF.Settings` | accepted but ignored (see below) |
| none | `MoretusPDF.Operations` | `PdfMerger` (replaces `Document.Merge` / `DocumentOperation` for appending existing PDFs) |

A typical start-up line ports as is:

```csharp
MoretusPDF.Settings.License = LicenseType.Community; // accepted and ignored: MoretusPDF is MIT
FontManager.RegisterFont(File.OpenRead("Roboto-Regular.ttf"));
```

## Supported and identical

These members have the same name, parameters, return type and behaviour as in QuestPDF. Only parameter *names* may differ; see the mismatch table.

- **Document:** `Document.Create`, `WithMetadata`, `WithSettings`, `GetMetadata`, `GetSettings`, and `IDocument` with `Compose` (required) plus `GetMetadata`/`GetSettings` (default implementations). Also `DocumentMetadata.Default`, `DocumentSettings.Default`, `GeneratePdf()`, `GeneratePdf(Stream)` and `GeneratePdf(string filePath)`.
- **Page:** `Page`, `Size(PageSize)`, `Size(width, height, Unit)`, `Margin`, `MarginHorizontal/Vertical/Left/Right/Top/Bottom`, `PageColor`, `DefaultTextStyle` (style or `Func`), `Header`, `Content`, `Footer`, `Background`, `Foreground`.
- **Layout:** `Column` (`Item`, `Spacing`), `Row` (`RelativeItem`, `ConstantItem`, `Spacing`), `Table` (`ColumnsDefinition`, `RelativeColumn`, `ConstantColumn`, `Header`, `Cell`, `ColumnSpan`), `Layers` (`Layer`, `PrimaryLayer`).
- **Modifiers:** `Padding*`, `Border*`, `BorderColor`, `Background`, `AlignLeft/Center/Right/Top/Middle/Bottom`, `Width`, `MinWidth`, `MaxWidth`, `Height`, `MinHeight`, `MaxHeight`, `ScaleToFit`, `Element(Action<IContainer>)`, `Element(Func<IContainer, IContainer>)`, `DefaultTextStyle`.
- **Text:** `Text(string)` returns a `TextBlockDescriptor` with `AlignLeft/Center/Right`. `Text(Action<TextDescriptor>)` provides `Span`, `Line`, `EmptyLine`, `CurrentPageNumber`, `TotalPages`, `DefaultTextStyle` and `AlignLeft/Center/Right`. The styles on spans and on `TextStyle` are `FontSize`, `FontFamily`, `FontColor`, `Bold`, `Italic` and `LineHeight`; spans also take `Style(TextStyle)`.
- **Graphics:** `Image(byte[] | Stream | string path)` with `FitWidth`, `FitHeight`, `FitArea` and `FitUnproportionally`; `LineHorizontal`, `LineVertical`, `LineColor`.
- **Helpers:**
  - `Colors`: the full Material palette. That is 19 hues, each with `Lighten5`…`Lighten1`, `Medium` and `Darken1`…`Darken4`, plus `Accent1`…`Accent4` except for Brown, Grey and BlueGrey. `Black`, `White` and `Transparent` are also included.
  - `PageSizes`: every QuestPDF name, namely `A0`–`A10`, `B0`–`B10`, `C0`–`C10`, `Env10`, `EnvC4`, `EnvDL`, `Executive`, `Legal`, `Letter`, `Ledger`, `Tabloid`, `Postcard`, `ARCH_A`–`ARCH_E3` and `PointsPerInch`.
  - `PageSize.Landscape()`, `PageSize.Portrait()` and `new PageSize(w, h, Unit)`.

## Behaviour differences

| Topic | QuestPDF | MoretusPDF |
|---|---|---|
| Colour type | Since 2024.10, `Colors.*` are `Color` values (`static readonly`), and parameters are `Color`. | `Colors.*` are `const string` (`"#RRGGBB"`), and every parameter is a `string`. The `Color` struct exists and converts implicitly to and from `string` and `uint`, so `Color accent = Colors.Blue.Medium; x.Background(accent);` compiles. `Colors.Red.Medium.WithAlpha(…)` does not compile, because the constant is a string. Write `((Color)Colors.Red.Medium).WithAlpha(…)` instead. Partial alpha is painted opaque. |
| Page size values | Rounded to whole points (A4 = 595 × 842). | Exact ISO/ANSI conversions (A4 = 595.2756 × 841.8898), so sizes differ by less than 1 pt. `Ledger` (11 × 17 in, portrait) and `Tabloid` (17 × 11 in, landscape) keep QuestPDF's orientation, even though the print trade usually uses the opposite names. |
| `PageSize` | A class in `QuestPDF.Helpers`, with public fields `Width` and `Height`. `Landscape`/`Portrait` are extension methods. | A `readonly record struct` in `MoretusPDF.Infrastructure`, with properties. `new PageSize(…)` needs `using MoretusPDF.Infrastructure;`, which QuestPDF documents already import. A `PageSize` cannot be `null`. |
| `Settings` | Global, mutable configuration. | Every setter is ignored and every getter returns the behaviour MoretusPDF actually has (`License` is `null`, `UseEnvironmentFonts` is `false`, and so on). MoretusPDF keeps no global mutable state other than the font registry. |
| Fonts | System fonts plus the bundled Lato. Text without a family uses Lato. | Only fonts registered through `FontManager`, never system fonts. Text without a family, or with an unknown family, uses the first registered family. A character missing from the font prints as an empty box: there is no fallback. |
| Metadata dates | `CreationDate` and `ModifiedDate` default to `DateTime.Now`. | Nothing reads the clock. A date is written only if you set `CreationDate`/`ModifiedDate` (now `DateTimeOffset?`) or a `TimeProvider`. Explicit dates take precedence over the `TimeProvider`, and `ModifiedDate` defaults to the creation date. |
| `DocumentSettings` | `PdfA`, `CompressDocument`, `ImageRasterDpi`, `ImageCompressionQuality`, `ContentDirection`. | Only `Default` exists. Code that sets these properties does not compile, which makes the unsupported features visible. |
| `GeneratePdf(path)` | Writes the file. | Builds the PDF in memory, then writes the file. |

## Signature mismatches in supported members

Call sites that use positional arguments compile unchanged. A difference only shows up with named arguments, explicit types or method groups.

| Member | QuestPDF 2024.x | MoretusPDF | Impact |
|---|---|---|---|
| `TextDescriptor.CurrentPageNumber()` / `TotalPages()` | return `TextPageNumberDescriptor` (derived from `TextSpanDescriptor`, adds `Format(PageNumberFormatter)`) | return `TextSpanDescriptor` | `.Format(…)` does not compile |
| `TextSpanDescriptor.FontFamily` / `TextStyle.FontFamily` | `FontFamily(params string[] values)` (fallback list) | `FontFamily(string value)` | Calls with several families do not compile |
| `FontColor`, `BorderColor`, `Background`, `PageColor`, `LineColor` | `Color color` | `string value` / `string color` | Named argument `color:` fails on `FontColor`. `Color` arguments convert implicitly. |
| `LineColor` | `static void LineColor(this ILine, Color)` | `LineDescriptor LineColor(string)` (chainable) | None (superset) |
| `LineHorizontal` / `LineVertical` | parameter `thickness`, returns `QuestPDF.Elements.ILine` | parameter `size`, returns `LineDescriptor` | Named argument `thickness:` fails, and so does code that types the result as `ILine` |
| `Bold` | `Bold<T>(T)` without a parameter | `Bold<T>(T, bool value = true)` | None (superset) |
| `LineHeight` | parameter `factor` | parameter `value` | Named argument `factor:` fails |
| `TableColumnsDefinitionDescriptor.RelativeColumn` / `ConstantColumn` | parameter `width` | parameter `size` | Named argument `width:` fails |
| `ColumnSpan` | parameter `value` on `ITableCellContainer tableCellContainer` | same parameter | None |
| `Image(Stream)` | parameter `fileStream` | parameter `imageStream` | Named argument fails |
| `Element(...)` | adds optional `[CallerMemberName]`/`[CallerFilePath]` parameters used for debugging | no extra parameters | None at call sites |
| `IDocumentContainer.Page` | extension method `PageExtensions.Page` | interface member | None at call sites. Code that implements `IDocumentContainer` itself must change. |
| `DocumentMetadata.CreationDate` / `ModifiedDate` | `DateTimeOffset` | `DateTimeOffset?` | None for assignments. Reading `.Value` may be needed. |
| `DocumentMetadata` obsolete members | `ApplyCaching`, `ApplyDebugging`, `DocumentLayoutExceptionThreshold`, `ImageQuality`, `PdfA`, `RasterDpi` (all `[Obsolete]`) | absent | Code that sets them does not compile |
| `Text(object)`, `Text(object, TextStyle)`, `Span(string, TextStyle)` | present, `[Obsolete]` | absent | Use `Text($"{value}")` or `Span(text).Style(style)` |
| `RowDescriptor.RelativeColumn` / `ConstantColumn` | present, `[Obsolete]` | absent | Use `RelativeItem` / `ConstantItem` |
| `Settings` | also `DocumentLayoutExceptionThreshold`, `FontDiscoveryPaths` | absent | Remove the line |

## Not supported

These members of QuestPDF 2024.x do not exist in MoretusPDF. Code that uses them does not compile, so nothing degrades silently.

- **Layout:** `Row.AutoItem`, `Table.Footer`, `RowSpan`, `Row(n)`/`Column(n)` cell placement, `ExtendLastCellsToTableBottom`, `Inlined`, `MultiColumn`, `Grid`, `Decoration`, `Dynamic` components, `IComponent` with `Component(...)`, `PageBreak`, `EnsureSpace`, `ShowOnce`, `SkipOnce`, `ShowEntire`, `ShowIf`, `StopPaging`, `Unconstrained`, `Extend*`, `Shrink*`, `AspectRatio`, `Rotate*`, `Scale*`, `Flip*`, `Translate*`, `ContentFromRightToLeft`, `ContinuousSize`, `MinSize`, `MaxSize`, `Placeholder` and `Placeholders`.
- **Text:** `Justify`, `AlignStart`/`AlignEnd`, `ClampLines`, `ParagraphSpacing`, `ParagraphFirstLineIndentation`, `Hyperlink`, `SectionLink`, the page numbers of sections and locations, `Element` inside text, and the `Format` of page numbers. Styles not supported: font weights other than bold (`Thin`, `Light`, `Medium`, `SemiBold`, `ExtraBold`, `Black`…), `Underline`/`Strikethrough`/`Overline`/`Decoration*`, `Subscript`/`Superscript`, `LetterSpacing`, `WordSpacing`, `BackgroundColor`, `Direction*`, font features and `Fallback`.
- **Graphics and links:** shared `Image` objects (`Image.FromFile/FromBinaryData/FromStream`), dynamic images, `UseOriginalImage`, `WithCompressionQuality`, `WithRasterDpi`, `Svg`, `Canvas`, `Hyperlink`, `SectionLink` and `Section`.
- **Output:** `GenerateImages`, `GenerateSvg`, `GenerateXps`, `GeneratePdfAndShow`, the Companion app and the previewer, PDF/A, `Document.Merge`, `MergedDocument` and `DocumentOperation` (encryption, attachments, overlays). Use `PdfMerger` to append existing PDFs, and `PdfPage` to draw one page of another PDF as vectors.

## Licence

MoretusPDF is released under the MIT licence. This page describes QuestPDF's public API only to help with porting. No QuestPDF code or data is included. The colour values come from Google's published Material Design palette, and the page sizes from ISO 216/269 and the ANSI/ASME definitions.
