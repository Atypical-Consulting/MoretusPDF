# Porting from QuestPDF

MoretusPDF copies the public names, namespaces and call shapes of QuestPDF 2024.x and 2026.x (checked against 2026.9.2) for the subset it supports. Most documents port by replacing `QuestPDF.` with `MoretusPDF.` in the `using` directives. This page lists what maps one to one, what behaves differently, and what does not exist.

The comparison was made against the public API of QuestPDF 2024.10, 2024.12 and 2025.1.0 to 2026.9.2: the documentation at questpdf.com and the release notes on GitHub. No QuestPDF source code was used. MoretusPDF is an independent MIT-licensed implementation. QuestPDF and its licence terms are not involved.

`tests/MoretusPDF.Tests/HelpersPortingTests.cs` is written the way QuestPDF code usually is, with only the usings changed. If a change breaks that file, it breaks ports too.

## Namespace mapping

| QuestPDF | MoretusPDF | Contents |
|---|---|---|
| `QuestPDF.Fluent` | `MoretusPDF.Fluent` | `Document`, descriptors, fluent extension methods, `GeneratePdf`, `DocumentOperation` (`LoadFile`, `AddAttachment`, `Encrypt`, `Save`; see below) |
| `QuestPDF.Helpers` | `MoretusPDF.Helpers` | `Colors`, `PageSizes`, `Fonts` |
| `QuestPDF.Infrastructure` | `MoretusPDF.Infrastructure` | `IDocument`, `IContainer`, `IDocumentContainer`, `DocumentMetadata`, `DocumentSettings`, `TextStyle`, `Unit`, `Color`, `LicenseType`, `PageSize` (see below) |
| `QuestPDF.Drawing` | `MoretusPDF.Drawing` | `FontManager.RegisterFont`, `RegisterFontFromStream`, `RegisterFontFromFile`, `RegisterFontFromBinaryData`, `RegisterFontWithCustomName` |
| `QuestPDF.Drawing.Exceptions` | `MoretusPDF.Drawing.Exceptions` | `DocumentLayoutException`, `DocumentComposeException`, `DocumentDrawingException` |
| `QuestPDF.Settings` | `MoretusPDF.Settings` | accepted but ignored, except `CheckIfAllTextGlyphsAreAvailable`/`ThrowOnMissingTextGlyphs` (see below) |
| none | `MoretusPDF.Operations` | `PdfMerger` (replaces `Document.Merge` and `DocumentOperation.MergeFile` for appending existing PDFs); `PdfForm`, `FormField`, `FormFieldType` and `FormFillOptions` (reading and filling form fields, MoretusPDF only); `PdfSigner` and `SignatureOptions` (digital signatures, MoretusPDF only) |

A typical start-up line ports as is:

```csharp
MoretusPDF.Settings.License = LicenseType.Community; // accepted and ignored: MoretusPDF is MIT
FontManager.RegisterFont(File.OpenRead("Roboto-Regular.ttf"));
```

## Renamed in QuestPDF 2025–2026

QuestPDF renamed several members MoretusPDF supports and kept the old names as `[Obsolete]`. MoretusPDF accepts **both** names, and neither is obsolete, so code written against 2024.x and code written against 2026.x both compile warning-free (`TreatWarningsAsErrors` included). Each pair behaves identically.

**Alias policy:** a rename or signature change of a member MoretusPDF supports is accepted under the new name next to the old one. MoretusPDF never marks a name `[Obsolete]` because QuestPDF did, never changes a default and never adds a capability just because the name exists. Anything else lands under "Not supported". Names for features added later (for example `PDFA_Conformance`, see #9) follow the same rule: the QuestPDF 2026.x name is the one MoretusPDF adds.

| QuestPDF 2024.x | QuestPDF 2026.x | Since | Source | MoretusPDF |
|---|---|---|---|---|
| `TranslateX`, `TranslateY` | `OffsetX`, `OffsetY` | 2026.6.0 | [release 2026.6.0](https://github.com/QuestPDF/QuestPDF/releases/tag/2026.6.0), [Offset](https://www.questpdf.com/api-reference/offset.html) | both |
| `RotateLeft`, `RotateRight` | `RotateLayoutCounterclockwise`, `RotateLayoutClockwise` | 2026.7.3 | [release 2026.7.3](https://github.com/QuestPDF/QuestPDF/releases/tag/2026.7.3), [Rotate](https://www.questpdf.com/api-reference/rotate.html) | both |
| `Settings.UseEnvironmentFonts` | `Settings.UseSystemFonts` | 2026.9.0 | [release 2026.9.0](https://github.com/QuestPDF/QuestPDF/releases/tag/2026.9.0) | both (always `false`) |
| `Settings.CheckIfAllTextGlyphsAreAvailable` | `Settings.ThrowOnMissingTextGlyphs` | 2026.9.0 | [release 2026.9.0](https://github.com/QuestPDF/QuestPDF/releases/tag/2026.9.0) | both (same state) |
| `Settings.EnableDebugging` | `Settings.EnableDetailedLayoutErrors` | 2026.9.0 | [release 2026.9.0](https://github.com/QuestPDF/QuestPDF/releases/tag/2026.9.0) | both (ignored) |
| `FontManager.RegisterFont(Stream)` | `FontManager.RegisterFontFromStream(Stream)` | 2026.9.0 | [release 2026.9.0](https://github.com/QuestPDF/QuestPDF/releases/tag/2026.9.0), [Font management](https://www.questpdf.com/api-reference/text/font-management.html) | both |
| none | `FontManager.RegisterFontFromFile(string)`, `RegisterFontFromBinaryData(byte[])` | 2026.9.0 | same | new entry points over the same registration |
| `Border(width)` then `BorderColor(color)` | `Border(width, color)` | documented on questpdf.com | [Border](https://www.questpdf.com/api-reference/border.html) | both |
| `FontManager.RegisterFontWithCustomName`, `Helpers.Fonts` | deprecated, no replacement | 2026.9.0 | [release 2026.9.0](https://github.com/QuestPDF/QuestPDF/releases/tag/2026.9.0) | kept, not obsolete |
| `DocumentSettings.PdfA` | `PDFA_Conformance`, `PDFUA_Conformance` | 2025.12.0 | [Document settings](https://www.questpdf.com/concepts/document-settings.html) | `PDFA_Conformance` only (the 2026.x name): `PDFA_2B`, `PDFA_3B` and `PDFA_3U` generate PDF/A-2b, PDF/A-3b and PDF/A-3u; `PdfA` and `PDFUA_Conformance` are not supported |

Confirmed as changes but not renames of supported members: `EnsureSpace` takes an optional height that defaults to dynamic since 2025.1.4/2025.4.0 ([2025.4.0](https://github.com/QuestPDF/QuestPDF/releases/tag/2025.4.0); the page shows `EnsureSpace(100)`), and `LineColor` is chained after `LineHorizontal`/`LineVertical` ([Line](https://www.questpdf.com/api-reference/line.html)). `SemanticHeader1`–`6` became `SemanticHeading1`–`6` in 2026.9.0; MoretusPDF has no semantic tagging.

Leads that were not confirmed on questpdf.com or in a release note get no alias: the `StyledBoxExtensions` class name (kept as a mismatch row only: the class name matters only to static-call syntax), the `FontDiscoveryPaths` to `FontDiscoveryPath` rename (a discovery feature MoretusPDF does not have) and `GetSystemFonts`.

## Supported and identical

These members have the same name, parameters, return type and behaviour as in QuestPDF. Only parameter *names* may differ; see the mismatch table.

- **Document:** `Document.Create`, `WithMetadata`, `WithSettings`, `GetMetadata`, `GetSettings`, and `IDocument` with `Compose` (required) plus `GetMetadata`/`GetSettings` (default implementations). `Compose` runs once per generation, whatever the number of layout passes, so it may read a forward-only source or keep counters. Also `DocumentMetadata.Default`, `DocumentSettings.Default`, `GeneratePdf()`, `GeneratePdf(Stream)` and `GeneratePdf(string filePath)`.
- **Page:** `Page`, `Size(PageSize)`, `Size(width, height, Unit)`, `Margin`, `MarginHorizontal/Vertical/Left/Right/Top/Bottom`, `PageColor`, `DefaultTextStyle` (style or `Func`), `Header`, `Content`, `Footer`, `Background`, `Foreground`.
- **Layout:** `Column` (`Item`, `Spacing`), `Row` (`RelativeItem`, `ConstantItem`, `AutoItem`, `Spacing`), `Table` (`ColumnsDefinition`, `RelativeColumn`, `ConstantColumn`, `Header`, `Footer`, `Cell`, `ColumnSpan`, `RowSpan`, `Row(n)`/`Column(n)` placement, `ExtendLastCellsToTableBottom`), `Layers` (`Layer`, `PrimaryLayer`), `Grid` (`Columns`, `Spacing`, `HorizontalSpacing`, `VerticalSpacing`, `AlignLeft/Center/Right`, `Item(columns)`), `Decoration` (`Before`, `Content`, `After`), `Inlined` (`Spacing`, `HorizontalSpacing`, `VerticalSpacing`, `AlignLeft/Center/Right/Justify/SpaceAround`, `BaselineTop/Middle/Bottom`, `Item`), `MultiColumn` (`Columns`, `Spacing`, `Content`, `Spacer`, `BalanceHeight`), and `IComponent` with `Component(component)` and `Component<T>()`.
- **Pagination:** `PageBreak`, `EnsureSpace`, `ShowEntire`, `ShowOnce`, `SkipOnce`, `ShowIf`.
- **Modifiers:** `Padding*`, `Border*` (with `Border(width, color)`), `BorderColor`, `Background`, `AlignLeft/Center/Right/Top/Middle/Bottom`, `Width`, `MinWidth`, `MaxWidth`, `Height`, `MinHeight`, `MaxHeight`, `Extend`, `ExtendHorizontal`, `ExtendVertical`, `Unconstrained`, `AspectRatio`, `ScaleToFit`, `Element(Action<IContainer>)`, `Element(Func<IContainer, IContainer>)`, `DefaultTextStyle`, `Hyperlink(url)`, `Section(name)`, `SectionLink(name)`.
- **Transforms:** `Rotate(angle)`, `RotateLeft`/`RotateLayoutCounterclockwise`, `RotateRight`/`RotateLayoutClockwise`, `Scale`, `ScaleHorizontal`, `ScaleVertical`, `FlipHorizontal`, `FlipVertical`, `TranslateX`/`OffsetX`, `TranslateY`/`OffsetY`.
- **Text:** `Text(string)` returns a `TextBlockDescriptor` with `AlignLeft/Center/Right`, `Justify`, `ParagraphSpacing` and `ParagraphFirstLineIndentation`. `Text(Action<TextDescriptor>)` provides `Span`, `Line`, `EmptyLine`, `Hyperlink`, `SectionLink(text, name)`, `CurrentPageNumber` and `TotalPages` (both with `Format`), `BeginPageNumberOfSection`, `EndPageNumberOfSection`, `PageNumberWithinSection` and `TotalPagesWithinSection` (also with `Format`; the number is `null` in the first layout pass, and `PageNumberWithinSection` is `null` outside the section), `DefaultTextStyle` and the same alignment and paragraph settings. The styles on spans and on `TextStyle` are `FontSize`, `FontFamily` (with fallback families), `FontColor`, `Weight`, `Thin`…`ExtraBlack`, `Bold`, `Italic`, `LineHeight`, `Underline`, `Strikethrough`, `BackgroundColor`, `LetterSpacing`, `Superscript`, `Subscript` and `NormalPosition`; spans also take `Style(TextStyle)`.
- **Graphics:** `Image(byte[] | Stream | string path | Image)` with `FitWidth`, `FitHeight`, `FitArea`, `FitUnproportionally`, `UseOriginalImage`, `WithRasterDpi` and `WithCompressionQuality`; shared images with `Image.FromBinaryData`, `FromFile` and `FromStream`; `LineHorizontal`, `LineVertical`, `LineColor`; `Svg(string)` (SVG markup, or the path of an SVG file) and `Svg(SvgImage)` with `FitWidth`, `FitHeight` and `FitArea`, and shared drawings with `SvgImage.FromFile` and `SvgImage.FromText`.
- **Encryption:** `DocumentOperation.LoadFile(filePath, password)`, `Encrypt(DocumentOperation.Encryption256Bit)` and `Save(filePath)`, with `Encryption256Bit`'s `UserPassword`, `OwnerPassword`, `AllowPrinting`, `AllowContentExtraction`, `AllowAnnotation`, `AllowModification`, `AllowFillingForms`, `AllowAssembly` and `EncryptMetadata` (every flag `true` by default, as in QuestPDF). The output is AES-256 (standard security handler, revision 6), written by MoretusPDF itself: no qpdf is needed. MoretusPDF-only members: `DocumentOperation.FromBinaryData(pdf, password)`, `byte[] Save()`, `Encryption256Bit.Randomness`, `DocumentSettings.Encryption` (encrypts at generation, which QuestPDF cannot do), `MergeOptions.Encryption`, `MergeOptions.BasePassword` and `MergeDocument.Password`.
- **Helpers:**
  - `Colors`: the full Material palette. That is 19 hues, each with `Lighten5`…`Lighten1`, `Medium` and `Darken1`…`Darken4`, plus `Accent1`…`Accent4` except for Brown, Grey and BlueGrey. `Black`, `White` and `Transparent` are also included.
  - `PageSizes`: every QuestPDF name, namely `A0`–`A10`, `B0`–`B10`, `C0`–`C10`, `Env10`, `EnvC4`, `EnvDL`, `Executive`, `Legal`, `Letter`, `Ledger`, `Tabloid`, `Postcard`, `ARCH_A`–`ARCH_E3` and `PointsPerInch`.
  - `PageSize.Landscape()`, `PageSize.Portrait()` and `new PageSize(w, h, Unit)`.
  - `Fonts`: the same family name constants (`Fonts.Arial`, `Fonts.Lato`, `Fonts.TimesNewRoman`…). They are only names: see the Fonts row below for what happens when the family is not registered.
- **Post-processing:** `DocumentOperation.LoadFile(filePath, password)`, `AddAttachment(DocumentAttachment)` and `Save(filePath)`; `DocumentOperation.DocumentAttachment` with `Key`, `FilePath`, `AttachmentName`, `MimeType`, `Description`, `CreationDate`, `ModificationDate`, `Relationship` and `Replace`; `DocumentOperation.DocumentAttachmentRelationship` with `Data`, `Source`, `Alternative`, `Supplement` and `Unspecified`. The `DocumentOperation` and `DocumentAttachment` rows under "Behaviour differences" list where they differ.

## Behaviour differences

| Topic | QuestPDF | MoretusPDF |
|---|---|---|
| Colour type | Since 2024.10, `Colors.*` are `Color` values (`static readonly`), and parameters are `Color`. | `Colors.*` are `const string` (`"#RRGGBB"`), and every parameter is a `string`. The `Color` struct exists and converts implicitly to and from `string` and `uint`, so `Color accent = Colors.Blue.Medium; x.Background(accent);` compiles. `Colors.Red.Medium.WithAlpha(…)` does not compile, because the constant is a string. Write `((Color)Colors.Red.Medium).WithAlpha(…)` instead. Partial alpha is drawn with an ExtGState opacity, as in QuestPDF. |
| Page size values | Rounded to whole points (A4 = 595 × 842). | Exact ISO/ANSI conversions (A4 = 595.2756 × 841.8898), so sizes differ by less than 1 pt. `Ledger` (11 × 17 in, portrait) and `Tabloid` (17 × 11 in, landscape) keep QuestPDF's orientation, even though the print trade usually uses the opposite names. |
| `PageSize` | A class in `QuestPDF.Helpers`, with public fields `Width` and `Height`. `Landscape`/`Portrait` are extension methods. | A `readonly record struct` in `MoretusPDF.Infrastructure`, with properties. `new PageSize(…)` needs `using MoretusPDF.Infrastructure;`, which QuestPDF documents already import. A `PageSize` cannot be `null`. |
| `Settings` | Global, mutable configuration. `CheckIfAllTextGlyphsAreAvailable` (renamed `ThrowOnMissingTextGlyphs` in 2026.9.0) defaults to true while a debugger is attached, and to true everywhere since 2026.9.0. | `CheckIfAllTextGlyphsAreAvailable` and its 2026 name `ThrowOnMissingTextGlyphs` (one shared state) work as in QuestPDF: when true, text with a character that no registered font has fails with `DocumentDrawingException`. It defaults to false, debugger or not, so output never depends on the environment. Every other setter is ignored and every getter returns the behaviour MoretusPDF actually has (`License` is `null`, `UseEnvironmentFonts` and `UseSystemFonts` are `false`, and so on). QuestPDF 2026.9.0 also turned `UseSystemFonts` off by default, like MoretusPDF, but made glyph and font-family checks throw by default, which MoretusPDF does not. |
| Fonts | System fonts plus the bundled Lato. Text without a family uses Lato. | Only fonts registered through `FontManager`, never system fonts. Text without a family, or with an unknown family (`Fonts.Arial` when no Arial font is registered), uses the first registered family. Each character comes from the first listed family that has it, then from the registered fonts in registration order; a character found nowhere prints as the primary font's empty box. |
| Text shaping | Full shaping through HarfBuzz (ligatures, complex scripts, right-to-left). | Kerning only (GPOS pair adjustments and the legacy `kern` table), within one span and one font. No ligatures, complex scripts or right-to-left text. No automatic hyphenation. |
| Images | PNG, JPEG, WebP, BMP and more, resampled and re-encoded according to the quality settings. | PNG and JPEG only, never resampled or re-encoded: `WithRasterDpi` and `WithCompressionQuality` only validate their argument. Other formats throw `NotSupportedException`. `Image(Stream)` restores the position of a seekable stream after reading, where QuestPDF leaves it at the end. |
| SVG | Drawn as vectors, with `FitWidth`, `FitHeight` and `FitArea` (no `FitUnproportionally`). The documentation lists no unsupported SVG features. | Drawn as PDF vector operators in a Form XObject, written once per document. Supported: `svg`, `g`, `a`, `path` (every command, arcs included), `rect`, `circle`, `ellipse`, `line`, `polyline`, `polygon`, `defs`, local `use` and `symbol`, `clipPath` in user space units, `text` and `tspan` drawn with the registered fonts (no system fonts; positions, anchors, font properties, fallback, kerning), `<style>` sheets with element, class and id selectors, and `linearGradient`, `radialGradient` and `pattern` as `fill` or `stroke` (`spreadMethod` `pad`, `reflect` and `repeat`; a `url(#id)` naming no paint server paints its fallback colour, or nothing); `fill`, `stroke` and the `stroke-*` properties, `fill-rule`, `opacity`, `fill-opacity`, `stroke-opacity`, `color`/`currentColor`, `display`, `visibility` and `transform`, from attributes and the inline `style` attribute. `opacity` on a group composites it as one transparency group. `filter`, `mask`, markers, `<image>`, `<foreignObject>`, `<switch>`, nested `<svg>`, `<textPath>`, scripts, animation and CSS beyond element, class and id selectors throw `NotSupportedException` naming the feature. A clip path with several children clips to their exact union (through an alpha soft mask when its children could cancel each other). `InvalidDataException` messages name the element, as `(in <rect id="logo">)`, and the offending value. A DOCTYPE is skipped; an entity reference, a reference to another file, a `use` cycle, nesting deeper than 256 elements (512 through `use`), more than 10 000 shapes, or out-of-range numbers throw `InvalidDataException`. |
| `Rotate(angle)` pivot | Since 2026.7.3 it turns around the element's centre. | It turns around the top-left corner, as in QuestPDF 2024.x. `RotateLayoutClockwise`/`RotateLayoutCounterclockwise` (quarter turns) are not affected. |
| Links on rotated content | Not compared. | A PDF link area is a rectangle, so a link on content rotated by an angle that is not a multiple of 90° covers the bounding box of the rotated content. |
| Metadata dates | `CreationDate` and `ModifiedDate` default to `DateTime.Now`. | Nothing reads the clock. A date is written only if you set `CreationDate`/`ModifiedDate` (now `DateTimeOffset?`) or a `TimeProvider`. Explicit dates take precedence over the `TimeProvider`, and `ModifiedDate` defaults to the creation date. |
| `DocumentSettings` | `PdfA`, `PDFUA_Conformance`, `CompressDocument`, `ImageRasterDpi`, `ImageCompressionQuality`, `ContentDirection`. | `Default`, `PDFA_Conformance` and the MoretusPDF-only `Attachments` and `Encryption` (see the attachment and encryption rows) exist. Code that sets the other properties does not compile, which makes the unsupported features visible. |
| `DocumentSettings.PDFA_Conformance` | QuestPDF 2026.x names the levels `PDFA_*` (the docs show `PDFA_3B`). | `PDFA_2B`, `PDFA_3B` and `PDFA_3U` write PDF/A-2b, PDF/A-3b and PDF/A-3u (validated with veraPDF): XMP metadata, an embedded sRGB output intent and transparency groups, and the output stays deterministic (QuestPDF's is not). PDF/A-3u accepts the same documents as PDF/A-3b, because every font gets a ToUnicode map. Any other level throws `NotSupportedException`. PDF/A mode throws `DocumentDrawingException` for a character no registered font has, a CMYK JPEG, and `PdfPage`. PDF/A allows attachments only at part 3: `PDFA_2B` with `DocumentSettings.Attachments` throws `InvalidOperationException`. `PdfMerger` and `DocumentOperation` output is not PDF/A. |
| Attachments and XMP at generation | None: files are attached after `GeneratePdf` with `DocumentOperation.AddAttachment`, and custom XMP is added with `DocumentOperation.ExtendMetadata`. | The MoretusPDF-only `DocumentSettings.Attachments` (never null, so a collection initializer works) embeds files while the document is generated, and the MoretusPDF-only `DocumentMetadata.XmpExtension` adds custom XMP: one or more `rdf:Description` elements, appended verbatim to the XMP packet, with every prefix other than `rdf:` declared in the fragment. `XmpExtension` needs PDF/A (without it no XMP is written), otherwise `InvalidOperationException`; a malformed fragment, one whose top-level elements are not `rdf:Description`, or one holding a processing instruction, a comment or a CDATA section, throws `InvalidDataException`. Two attachments with the same `Key` throw `InvalidOperationException`. Everything is checked before `Compose` runs. See "Porting the ZUGFeRD recipe" below. |
| `DocumentOperation` | Post-processes an existing PDF: pages, overlays, attachments, encryption and XMP metadata. | Only `LoadFile`, `AddAttachment`, `Encrypt` and `Save(filePath)`, plus the MoretusPDF-only `FromBinaryData(byte[])` and `Save()`, which returns the bytes. The PDF is re-written through `PdfMerger`, so the output is deterministic and keeps the pages, outline, named destinations, layers, attachments and information dictionary, but not the XMP packet: it is never PDF/A, and `ExtendMetadata` is absent. A password passed to `LoadFile` or `FromBinaryData` opens an encrypted source, whose attachments are kept like any other's; with `Encrypt`, the attachments are encrypted with the rest of the result (see `DocumentOperation.Save` and the encryption rows). The other members do not compile (see "Not supported"). |
| `DocumentAttachment` | Built from `FilePath`, whose dates come from the file system. | `FilePath` or the MoretusPDF-only `Content` (`byte[]`): exactly one, else `ArgumentException`. `FilePath` is read into memory when the PDF is generated or saved, and its file-system dates are never used. The dates come from `CreationDate` and `ModificationDate`, else, at generation, from the document's dates; never from the clock (`AddAttachment` leaves unset dates out). `Key` defaults to the file name of `FilePath`, else `AttachmentName`; `AttachmentName` defaults to `Key`. `MimeType` defaults to `application/octet-stream` and must be `type/subtype`, without parameters (`text/xml`, not `text/xml; charset=utf-8`). No `/CheckSum` is written, and the embedded streams are Flate-compressed. `AddAttachment` with a `Key` the source already has replaces that attachment when `Replace` is true; otherwise `Save` throws `ArgumentException`. |
| `GeneratePdf(path)` | Writes the file. | Builds the PDF in memory, then writes the file. |
| Encryption salts and IVs | Random on every run. | Deterministic by default: the file key, salts, `/Perms` filler and every IV are derived with HMAC-SHA256 from the permissions and the content; the passwords reach the file key (and so the IVs) only through the slow revision 6 hash, never the salts, so the same document and passwords give the same bytes without letting a salt check a password guess. Set `Encryption256Bit.Randomness` (for example `RandomNumberGenerator.Create()`) to draw them from a random source instead. |
| Encryption passwords | Passed to qpdf as given. | An empty `OwnerPassword` takes the `UserPassword` (so whoever has the open password also has every permission: set an owner password to keep the restrictions); both empty, or a password SASLprep reduces to nothing, throws `ArgumentException`. `LoadFile`/`FromBinaryData` and the merge passwords also try the prepared form, so a file encrypted with a non-ASCII password reopens with the same string. Passwords go through a documented subset of SASLprep (RFC 4013): non-ASCII spaces become spaces, "mapped to nothing" characters are dropped, NFKC, prohibited characters throw `ArgumentException`, no bidi or unassigned-code-point checks; the UTF-8 is cut at 127 bytes. A non-ASCII password on a runtime without normalisation data (globalization-invariant mode) throws `NotSupportedException`. |
| Encryption permissions | `Allow*` flags. | Mapped to `/P` per ISO 32000-2 Table 22: `AllowPrinting` sets bits 3 and 12 (high-quality printing), `AllowModification` bit 4, `AllowContentExtraction` bit 5, `AllowAnnotation` bit 6, `AllowFillingForms` bit 9, `AllowAssembly` bit 11; bit 10 (accessibility) is always set. All allowed is `/P -4`, all denied `/P -3392`. Encryption together with `PDFA_Conformance` throws `InvalidOperationException`: PDF/A forbids encryption. |
| Form fields | None: QuestPDF draws no interactive fields and cannot fill or flatten an existing form. | MoretusPDF only, with no QuestPDF equivalent: `TextField`, `CheckBox`, `RadioButton`, `ComboBox` and `ListBox` on a container (with `Value`, `Multiline`, `MaxLength`, `AlignLeft`/`AlignCenter`/`AlignRight`, `Checked`, `ExportValue`, `Selected`, `Editable`, `ReadOnly`, `Required`, `Tooltip`, `FontSize`, `FontColor`), and `PdfForm.GetFields`/`PdfForm.Fill` with `FormFillOptions` (`FontFamily`, `Flatten`) in `MoretusPDF.Operations`. Code ported from QuestPDF never meets them. `PdfMerger` and `DocumentOperation` keep the widgets as annotations but not `/AcroForm`. |
| Digital signatures | None: QuestPDF 2026.9.2 has no signing API. | MoretusPDF only, with no QuestPDF equivalent: `SignatureField(name)` on a container reserves an empty signature field, and `PdfSigner.Sign(pdf, SignatureOptions)` in `MoretusPDF.Operations` signs any PDF (PAdES B-B, RSA or ECDSA P-256, SHA-256) as an incremental update. Code ported from QuestPDF never meets them. Not available in the browser. |
| `DocumentOperation.Save` | Rewrites the file with qpdf. | Rewrites the file through `PdfMerger.Merge`, so like a merge result it keeps pages, links, bookmarks, named destinations, layers, attachments and the information dictionary, but not the XMP metadata packet. The result is written unencrypted unless `Encrypt` is called, so a password-protected source opened with its password (or a source protected with an owner password only) is saved without its protection: call `Encrypt` to protect the result again. |
| Spacing values | Not compared; QuestPDF's public documentation does not describe negative or non-finite spacing. | `Column`, `Row`, `Grid`, `Inlined` and `MultiColumn` spacing throws `ArgumentOutOfRangeException` for a negative, NaN or infinite value. Code that passed such a value to QuestPDF throws here. |

### Porting the ZUGFeRD recipe

QuestPDF's ZUGFeRD example takes three steps: `GeneratePdf` as PDF/A-3b, then `DocumentOperation.LoadFile(…).AddAttachment(…)` with the invoice XML, and `ExtendMetadata` with the Factur-X XMP. In MoretusPDF the re-written file would lose its XMP packet and so its PDF/A conformance, so the recipe becomes one `GeneratePdf` with settings. The result is deterministic and passes veraPDF `--flavour 3b`. MoretusPDF builds neither the invoice XML nor the Factur-X XMP: both come from the caller.

```csharp
using MoretusPDF.Fluent;
using MoretusPDF.Infrastructure;

public sealed class Invoice(byte[] xml, string facturXXmp, DateTimeOffset issued) : IDocument
{
    public DocumentSettings GetSettings() => new()
    {
        PDFA_Conformance = PDFA_Conformance.PDFA_3B,
        Attachments =
        {
            new()
            {
                Key = "factur-x.xml",
                Content = xml,   // or FilePath = "factur-x.xml"
                MimeType = "text/xml",
                Description = "Factur-X invoice",
                Relationship = DocumentOperation.DocumentAttachmentRelationship.Alternative,
            },
        },
    };

    public DocumentMetadata GetMetadata() => new()
    {
        Title = "Invoice 2026-042",
        CreationDate = issued,       // also the attachment's dates
        XmpExtension = facturXXmp,   // the pdfaExtension schema description and the fx: properties
    };

    public void Compose(IDocumentContainer container) { /* the visible invoice */ }
}
```

## Signature mismatches in supported members

Call sites that use positional arguments compile unchanged. A difference only shows up with named arguments, explicit types or method groups.

| Member | QuestPDF 2024.x | MoretusPDF | Impact |
|---|---|---|---|
| `FontColor`, `BorderColor`, `Background`, `PageColor`, `LineColor`, `BackgroundColor` | `Color color` | `string color` | None: `Color` arguments convert implicitly, and the parameter names match |
| `LineColor` | 2024.x: `static void LineColor(this ILine, Color)`. 2026.x: chained after `LineHorizontal`/`LineVertical` ([Line](https://www.questpdf.com/api-reference/line.html)) | `LineDescriptor LineColor(string)` (chainable) | None |
| `EnsureSpace` | `EnsureSpace(float? minHeight)` in 2024.x, `EnsureSpace(float)` in 2026.x docs (`EnsureSpace(100)`) | `EnsureSpace(float minHeight = 150)` | None at call sites |
| `Border*`, `BorderColor`, `Background` | extension methods of `StyledBoxExtensions` (2026.x) | extension methods of `ElementExtensions` | Only for code that calls the static class by name |
| `LineHorizontal` / `LineVertical` | return `QuestPDF.Elements.ILine` | return `LineDescriptor` | Code that types the result as `ILine` fails |
| `Bold` | `Bold<T>(T)` without a parameter | `Bold<T>(T, bool value = true)` | None (superset) |
| `ColumnSpan` | parameter `value` on `ITableCellContainer tableCellContainer` | same parameter | None |
| `Element(...)` | adds optional `[CallerMemberName]`/`[CallerFilePath]` parameters used for debugging | no extra parameters | None at call sites |
| `IDocumentContainer.Page` | extension method `PageExtensions.Page` | interface member | None at call sites. Code that implements `IDocumentContainer` itself must change. |
| `DocumentMetadata.CreationDate` / `ModifiedDate` | `DateTimeOffset` | `DateTimeOffset?` | None for assignments. Reading `.Value` may be needed. |
| `DocumentMetadata` obsolete members | `ApplyCaching`, `ApplyDebugging`, `DocumentLayoutExceptionThreshold`, `ImageQuality`, `PdfA`, `RasterDpi` (all `[Obsolete]`) | absent | Code that sets them does not compile |
| `Text(object)`, `Text(object, TextStyle)`, `Span(string, TextStyle)` | present, `[Obsolete]` | absent | Use `Text($"{value}")` or `Span(text).Style(style)` |
| `RowDescriptor.RelativeColumn` / `ConstantColumn` | present, `[Obsolete]` | absent | Use `RelativeItem` / `ConstantItem` |
| `Settings` | also `DocumentLayoutExceptionThreshold`, `FontDiscoveryPaths` | absent | Remove the line |

## Not supported

These members of QuestPDF 2024.x do not exist in MoretusPDF. Code that uses them does not compile, so nothing degrades silently.

- **Layout:** `Dynamic` components, `StopPaging`, `Shrink*`, `ContentFromRightToLeft`, `ContinuousSize`, `MinSize`, `MaxSize`, `Placeholder` and `Placeholders`.
- **Sections:** a `Section` with empty content is still a link destination (it sits where its content would start); a link to a section that is never laid out (missing name, `ShowIf(false)`) fails at generation with a `DocumentLayoutException` naming it.
- **Text:** `AlignStart`/`AlignEnd`, `ClampLines`, the page numbers of locations (only the section ones exist), `Element` inside text. Styles not supported: `Overline`, `Decoration*` (wavy, dotted…), `WordSpacing`, `Direction*` and font features.
- **Graphics and links:** dynamic images, BMP/WebP/GIF images, the SVG features listed under "Behaviour differences", `Canvas`.
- **Output:** `GenerateImages`, `GenerateSvg`, `GenerateXps` (QuestPDF removed XPS in 2026.8.0), `GeneratePdfAndShow`, the Companion app and the previewer, PDF/A levels other than 2b, 3b and 3u, `Document.Merge`, `MergedDocument`, and the `DocumentOperation` members other than `LoadFile`, `AddAttachment`, `Encrypt` and `Save` (`Encryption40Bit`, `Encryption128Bit`, `Decrypt`, `RemoveRestrictions`, `TakePages`, `MergeFile`, `OverlayFile`, `UnderlayFile`, `Linearize`, `ExtendMetadata` are absent). Use `PdfMerger` to append existing PDFs (with `MergeDocument` and `PageSelection` for the page ranges `DocumentOperation.MergeFile` takes, such as `"1-3,5,8-"`, and `MergeOptions.Info` for the metadata), and `PdfPage` to draw one page of another PDF as vectors.
- **2026-only capabilities:** `FontManager.RegisterFontsFromDirectory`, `RegisterFontFromEmbeddedResource`, `GetRegisteredFonts`, `GetSystemFonts`; `Settings.FontDiscoveryPath`, `ThrowOnMissingFontFamilies` and `TemporaryStoragePath`; border alignment and gradients, shadows and rounded corners; semantic tagging (`SemanticHeading1`–`6`); `DocumentSettings.PDFUA_Conformance` and semantic tagging; `PDFA_Conformance` is supported at levels `PDFA_2B` (#9), `PDFA_3B` and `PDFA_3U` (#83).

## Licence

MoretusPDF is released under the MIT licence. This page describes QuestPDF's public API only to help with porting. No QuestPDF code or data is included. The colour values come from Google's published Material Design palette, and the page sizes from ISO 216/269 and the ANSI/ASME definitions.
