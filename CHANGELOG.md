# Changelog

All notable changes to this project are documented here.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Demo

- MoretusPDF Studio (`demo/`), a Blazor WebAssembly app styled with DaisyBlazor and published to GitHub Pages at https://atypical-consulting.github.io/MoretusPDF/. It generates and merges PDFs in the browser, so nothing is uploaded. It has an invoice generator (live preview, EN/FR/NL, VAT breakdown, SVG or raster logo, PDF/A-2b, JSON import and export), a PDF merger that lists skipped files with their reason, and a gallery of samples with their C# source. The demo has its own solution (`demo/MoretusPDF.Demo.slnx`), tests and workflow (`.github/workflows/demo.yml`), and the library's build and CI are unchanged.
- MoretusPDF Studio starts faster: on a first visit over a Fast 4G profile, it becomes usable in about 6.0 s instead of 8.7 s, and it downloads 4.8 MB instead of 7.4 MB. It renders before the fonts arrive and loads Roboto Light only for the Typography sample. It counts pages without PdfPig. PdfPig and `System.Text.Encoding.CodePages` are lazy-loaded when the Merge page opens. The published `.br` files are decoded in the browser, because GitHub Pages serves only gzip. While the app loads, the page shows its real header and a progress bar.
- The C# code on Home and in the Gallery is syntax-highlighted by a small tokenizer written in the app. Its colours reach WCAG AA contrast in every theme, and Copy still copies the exact source. A polish pass closed the gap under the Home hero, marks code that scrolls sideways, links the footer to the commit the site was built from (`main · <sha>`) and fixes contrast and tap targets on Merge and Invoice.
- The demo workflow now runs the browser check (`demo/docs/verify/verify.js`, Playwright) against the published site on every pull request and on `main`, before anything is deployed, and uploads its screenshots when it fails. The merge service's handling of a file that fails late in the merge is covered by tests.
- The home page sample now lives in the documents library (`HelloSample`), and a test fails when the code shown on Home stops matching the code `Create` runs.
- Every route of MoretusPDF Studio is a page of its own for search engines and link previews. The publish writes `invoice.html`, `merge.html` and `gallery.html` next to `index.html` from one route list (`demo/MoretusPDF.Demo/Site/Site.targets`), so GitHub Pages answers `/invoice` with a 200 instead of a 404. Each page carries its own title, description, canonical URL, OpenGraph and Twitter card tags (the repository's social card as the image), and shows its heading and lead before the app starts, so a crawler without JavaScript reads them. The site also has a `sitemap.xml`, JSON-LD on the home page and an apple-touch-icon, and `404.html` is `noindex`. Its `robots.txt` points to the sitemap, but crawlers only read the one at the host root (`atypical-consulting.github.io/robots.txt`), so the sitemap still has to be submitted to search engines by hand. The app keeps the title and these tags in step on every navigation.
- MoretusPDF Studio has a toolbox shell that later tools plug into. `ToolCatalog` (`demo/MoretusPDF.Demo/Services/`) is the one list of tools: it drives the Home tools grid (grouped by category), the navbar's Tools menu (a native popover, also in the loading shell), the mobile menu and a Ctrl+K / Cmd+K search palette (a modal dialog that matches titles and keywords, works from the keyboard and gives the focus back on Escape). It also decides which pages lazy-load PdfPig, so adding a tool means one catalog entry, its page and its route in `Site.targets`, and a test checks the catalog against the route list. "Continue with..." hands a result to any tool that accepts its media type through an in-memory `Workspace` (capped, never stored), so an invoice opens in Merge without a download. New shared components: `FileDropZone` (drop or pick several files, type and size checks with the reason in a `ProblemAlert`, sizes shown), now used by Merge; and `CodePanel` (highlighted C# with Copy), now used by the Home hero. `PageOverlay` (`demo/MoretusPDF.Demo.Documents/Overlay/`) is the engine for the stamp tools: it redraws every page of a PDF with `PdfPage` and draws the caller's overlay on a layer above, keeping page count and sizes (rotated pages come out upright), with deterministic output. Links, annotations and form fields of the source are not carried over.
- MoretusPDF Studio has an Inspect tool at `/inspect`. Drop a PDF to see its page count and sizes, PDF version, Info fields, fonts, image count, bookmarks and whether its XMP claims PDF/A (a claim, not a validation); extract the text per page, copy it or download it as UTF-8 `.txt` (best effort, in PdfPig's reading order); or repair a damaged file, which rewrites it through `PdfMerger.Merge` and reports whether a strict reader could open it before and after. Repair keeps pages, links, bookmarks, named destinations, layers and the Info fields; form fields stay visible but are no longer fillable, and the XMP metadata, tags and protection are not carried over. Encrypted files are reported as unreadable, not opened. The readers are `PdfInspector` and `PdfRepairService` in `MoretusPDF.Demo.Documents/Tools`, covered by unit tests and a `verify.js` smoke test. Like `/merge`, the page loads PdfPig only when it opens, so no other page downloads more.
- A reusable `PageThumbnails` component (`demo/`) shows a PDF as a grid of page thumbnails drawn by pdf.js, for the upcoming page organizer. pdf.js 6.5.438 is vendored under `wwwroot/js/pdfjs/` with its Apache-2.0 licence, version and checksums, and is fetched only when a PDF is first opened, so no existing page downloads more. Pages are drawn lazily as they near the viewport, at most three at a time, nothing is uploaded, and the component never changes the PDF: selection, drag and Alt+arrow reordering, rotation and deletion update an in-memory `PageList` and raise events.
- MoretusPDF Studio can be installed as an app and works offline. A web app manifest (with 192, 512 and maskable icons) makes it installable, and a service worker (`wwwroot/service-worker.published.js`) registers once the first visit has started the app, so that visit loads as before, then caches the build's boot files. The worker reads the boot list from the build itself: the route pages from `sitemap.xml`, the files `index.html` loads, and the assemblies of the boot manifest inside `dotnet.js`, cached as the `.br` files that `js/boot.js` decodes. Lazy assemblies, fonts and other modules are cached the first time the app uses them. Repeat visits take every content-hashed boot file from the cache, and after one online visit every route (deep links under `/MoretusPDF/` included) starts offline from its cached page; `404.html` is never cached. Pages and unhashed files are fetched from the network first, so a deploy is live on the next load and an old worker can never pin a visitor to an old build. When a new deploy is ready, a toast offers to reload (never on its own, so an invoice in progress is not interrupted), and the reload removes the previous build's cache. A `killSwitch` constant in the worker removes it from every browser if it ever misbehaves. The browser check covers installability, the repeat visit, every route offline, the update toast and the kill switch.
- MoretusPDF Studio has an Images to PDF tool at `/images-to-pdf`. Drop PNG, JPEG and SVG files, reorder them, choose A4, Letter or a page that fits each image, the orientation, margin and fit, and get one PDF with one image per page. An SVG stays vector, a file that cannot be read is named with the reason while the others still convert, and a C# panel shows the code for the current settings. The generation is `ImagesToPdf` in `MoretusPDF.Demo.Documents`, covered by unit tests.
- MoretusPDF Studio has a page layout tool at `/page-layout` for printing a PDF differently from how it was made. It puts 2, 4, 6 or 9 pages on each sheet (reading along the rows or down the columns, with optional borders and a gap), makes a saddle-stitch booklet (pages padded with blanks to a multiple of 4 and ordered so that a double-sided print folds into a booklet, for example 8 1 2 7 / 6 3 4 5 for 8 pages), or fits every page to A4 or Letter keeping its proportions, landscape pages included. Each page is drawn unchanged as vector graphics with `PdfPage` inside `Row` and `Column` cells (`PageLayout` in `demo/MoretusPDF.Demo.Documents/Tools/`, with the page arithmetic apart in `Imposition`), so text stays sharp and rotated pages come out upright. The page shows the C# for the chosen settings, says that links, forms and bookmarks of the source are not kept, and uploads nothing. It reads page sizes with PdfPig, loaded only for this tool and Merge.
- MoretusPDF Studio has a Page numbers tool (`/page-numbers`). Drop a PDF, pick a format (`Page {n} of {total}`, `{n}` or your own text with both tokens), one of six positions, the start number, the font size and an optional header and footer, and every page is stamped as vector text over the original. "Skip the first page" leaves a cover bare and starts the numbering on the second page. A notice says that links, form fields and annotations of the source are not kept, because the pages are redrawn with `PdfPage`. The C# for the current settings is shown next to the result, the result can be sent on with "Continue with...", and nothing is uploaded. The logic is `PageNumbers.Create` over `PageOverlay`, tested through PdfPig text and page sizes (portrait, landscape and rotated pages). `PageOverlay.Apply` now reports a page count that PdfPig and the importer disagree on as an `InvalidDataException`, and leaves an exception thrown by the caller's overlay untouched.
- MoretusPDF Studio has a Watermark and sign tool (`/watermark`). It stamps text (angle, colour, opacity, centred or tiled), a PNG, JPEG or SVG image, a signature drawn on a pad (mouse, pen or touch) or a signature typed in italics on the pages you choose (`all`, `1-3,5`), at one of nine positions, with the C# behind it. It is built on `PageOverlay`, so links and form fields of the source are not kept, and the page says that a visual signature is not a digital one. The generation is `Stamp` in the documents library, and the pad is a small script (`wwwroot/js/signaturepad.js`) loaded only when the Sign mode is shown.

### Performance

- Generating a document that imports no PDF page no longer loads PdfPig: the imported-forms loop of the resource writer moved into its own method that runs only when a page is imported. This lets a Blazor WebAssembly app lazy-load PdfPig (about 1.9 MB less on a cold visit). The output bytes are unchanged, and a test renders in an isolated load context that refuses PdfPig.
- Text layout and drawing allocate about half as much, and the output bytes are unchanged. On the benchmark's justified report, the 5-page document goes from 12,953 KB to about 6,760 KB allocated (-49 %) and the 300-paragraph one from 122,983 KB to about 62,130 KB (-49 %); Gen2 collections on the small report drop from 375 to 16 per 1,000 runs. Numbers and the content stream are written without temporary strings, and static text keeps its laid-out lines between the two layout passes.

### Fixed

- A pattern in `Svg()` that would paint more than 1 000 000 tiles over the bounds of the shape it fills or strokes (a tiny tile on a large shape, also through `patternTransform` and on text) now throws `InvalidDataException` naming the `<pattern>`, before any tile is written. Output for valid input is unchanged.
- A link to a `Section` that is never laid out now fails with a clearer `DocumentLayoutException` that says an empty `Section` is still a valid target. Sections with empty content (empty text, zero height, empty `Column`, `Row`, `Table`, ...) are registered and resolve to where they sit; tests now pin this. Output bytes are unchanged.
- `Column.Spacing` and `Row.Spacing` now reject negative and non-finite values with `ArgumentOutOfRangeException`, like the `Grid`, `Inlined` and `MultiColumn` spacings. Valid input produces the same output bytes.

### Added

Existing PDFs:
- `PdfMerger.Merge(basePdf, groups, MergeOptions)` chooses the base pages to keep (`BasePages`), adds a quarter-turn rotation to them (`BaseRotation`) and changes the information dictionary (`Info`, a `DocumentInfoOverride` whose fields keep the value when null, remove it when empty and replace it otherwise; `ClearAll` drops the dictionary). `MergeGroup.From(separator, items, name)` takes `MergeDocument(Pdf, Pages, Rotation)` items, so each external PDF can be cut, reordered, repeated and rotated too. `PageSelection.Of(3, 1, 1)` and `PageSelection.Parse("1-3,5,8-")` give the 1-based pages. Only the selected pages and what they use are written, links and annotations included: a form field keeps only the widgets of kept pages, a page selected twice gets its own copy of its annotations, and an information entry that is removed or replaced is not copied at all. Bookmarks to a removed page are dropped (their children take their place), named destinations to it are dropped, and links on kept pages that pointed at it lose their target. A selected page a document does not have skips that document with a reason (the base document throws `ArgumentOutOfRangeException`). The existing `Merge(basePdf, groups)` writes the same bytes as before.

Layout:
- `Decoration` (`Before`, `Content`, `After`): a block drawn above and a block drawn below the content on every page the content spans.
- `Grid` (`Columns`, `Spacing`, `HorizontalSpacing`, `VerticalSpacing`, `AlignLeft/Center/Right`, `Item(columns)`): items spanning a number of columns, packed into rows.
- `Inlined` (`Spacing`, `HorizontalSpacing`, `VerticalSpacing`, `AlignLeft/Center/Right/Justify/SpaceAround`, `BaselineTop/Middle/Bottom`, `Item`): items wrapped into lines, with page breaks between lines and never inside an item.
- `MultiColumn` (`Columns`, `Spacing`, `Content`, `Spacer`, `BalanceHeight`): one content flowing through several columns of a page. A page break inside the content ends the column.
- `IComponent` with `Component(component)` and `Component<T>()`, to compose reusable pieces of layout.

Graphics:
- `Svg(string)` (SVG markup or the path of an SVG file), `Svg(SvgImage)` with `FitWidth`, `FitHeight` and `FitArea`, and `SvgImage.FromFile`/`SvgImage.FromText` for drawings parsed once and shared. SVG is drawn as PDF vectors in a Form XObject written once per document: paths (every command, arcs included), basic shapes, strokes with dashes, caps and joins, fill rules, transforms, opacity, `currentColor`, inline `style`, `defs`, `use`, `symbol` and `clipPath`. Unsupported features (filters, masks and more) throw `NotSupportedException` naming the feature, and hostile input throws `InvalidDataException`. No new dependency: the parser uses the built-in XML reader, which skips any DOCTYPE and never resolves entities or external files.
- `Image(...)` given an SVG file now says to use `Svg(...)` in its `NotSupportedException` message.
- SVG `opacity` on a `g`, `a`, `use`, `symbol` or the root `svg` composites the content as one transparency group, so overlapping children no longer show through each other.
- An SVG `clipPath` with several children clips to their exact union: children that could wind against each other (paths, polylines, polygons, mirrored shapes) or carry their own `clip-rule="evenodd"` become an alpha soft mask, so overlaps never cancel. Same-winding basic shapes still clip with a plain clipping path.
- SVG `<text>` and `<tspan>` are drawn with MoretusPDF's own fonts and text engine: registered families only, fallback, kerning, subsetting and ToUnicode, synthetic bold and italic, and the PDF/A refusal of characters no registered font has. `x`, `y`, `dx`, `dy` lists, `text-anchor`, `font-*`, `letter-spacing` and `xml:space` are honoured, and `fill`/`stroke` resolve like shapes (colours, gradients, patterns). `<textPath>`, `rotate`, `textLength`, `text-decoration` and other text features throw `NotSupportedException` naming them.
- SVG `<style>` sheets apply element, class and id selectors (and `rect.a#b` combinations, in lists) with the CSS cascade and `!important`. Other selectors and at-rules throw `NotSupportedException` naming them. Documents without SVG text produce the same bytes as before.
- SVG `linearGradient`, `radialGradient` and `pattern` paint `fill` and `stroke`: gradients become PDF shading patterns (stops, units, `gradientTransform`, `href` inheritance; stop opacities that vary go through a luminosity soft mask), and patterns become PDF tiling patterns (units, `viewBox`, `patternTransform`, `href` inheritance). A `url(#id)` that names no paint server paints its fallback colour, or nothing. Documents without SVG produce the same bytes as before.
- SVG gradients with `spreadMethod="reflect"` or `"repeat"` (linear and radial, focal circles included) no longer throw `NotSupportedException`: their stops are laid out period after period, mirrored on every other period for `reflect`, over the area the shape and its stroke paint, as one stitched shading. A spread that would need more than 100 000 stops over that area (a very short gradient on a large shape) throws `InvalidDataException` naming the gradient; gradients that pad write the same bytes as before.
- Every `InvalidDataException` from SVG names the element it was raised for, as `(in <rect id="logo">)`, and the offending value (path data, length, number, coordinates).

QuestPDF compatibility:
- `Section(name)`, `SectionLink(name)` (container and `TextDescriptor.SectionLink(text, name)`), and the section page numbers `BeginPageNumberOfSection`, `EndPageNumberOfSection`, `PageNumberWithinSection` and `TotalPagesWithinSection`, so a table of contents with clickable entries can be built. Sections are written as named destinations (a catalog `/Names /Dests` tree) and links as GoTo actions, so they survive `PdfMerger`. A document that only links stays single-pass; one that prints section numbers re-lays out like `TotalPages` does. A link to or number of a section that is never drawn throws `DocumentLayoutException`. Documents without sections are byte-identical.
- The QuestPDF 2026.x names for members that already existed, accepted next to the 2024.x names (neither is obsolete): `OffsetX`/`OffsetY` (`TranslateX`/`TranslateY`), `RotateLayoutClockwise`/`RotateLayoutCounterclockwise` (`RotateRight`/`RotateLeft`), `Settings.UseSystemFonts`, `Settings.ThrowOnMissingTextGlyphs` and `Settings.EnableDetailedLayoutErrors`, `FontManager.RegisterFontFromStream`, and `Border(width, color)`. Defaults do not follow QuestPDF 2026.9.0: `ThrowOnMissingTextGlyphs` stays `false`, and fonts still come only from `FontManager`.
- `FontManager.RegisterFontFromFile` and `FontManager.RegisterFontFromBinaryData`.
- `docs/porting-from-questpdf.md` now covers QuestPDF 2024.x and 2026.x (checked against 2026.9.2), with a table of the 2025-2026 renames and the alias policy.

Fixed with sections:
- A `Section` inside `MultiColumn` recorded its destination while the columns were measured on a scratch canvas, so the link jumped to the wrong spot; the measuring pass no longer records sections.

PDF/A:
- `DocumentSettings.PDFA_Conformance` (QuestPDF 2026.x name) with `PDFA_Conformance.PDFA_2B` generates PDF/A-2b: uncompressed XMP metadata mirroring `/Info`, an embedded sRGB output intent (ICC sRGB2014) and transparency page groups. The output is deterministic and validated with veraPDF in CI. PDF/A mode throws `DocumentDrawingException` for a character no registered font has, a CMYK JPEG and `PdfPage`; `PDFA_3B` and unknown levels throw `NotSupportedException`. Without it the output is byte-identical to before.

## [0.1.0] - 2026-12-16

### Added

Core:
- PDF writer that is fully managed and deterministic: no clock, no random identifier, and a content-addressed trailer `/ID`.
- QuestPDF-style fluent layout API: `Document`, `IDocument`, `Page`, `Column`, `Row`, `Table` with a repeated header and `ColumnSpan`, `Text` with styled spans, `CurrentPageNumber` and `TotalPages` (a second layout pass only when the document prints `TotalPages`), `Image`, `LineHorizontal`/`LineVertical`, `Layers`, `ScaleToFit`, padding, border, background, alignment and size constraints.
- `PdfPage`: draws a page of an existing PDF as a vector Form XObject, for example under every page to fill in an official form.
- `PdfMerger.Merge` and `PdfMerger.IsReadable`: append groups of external PDFs, each group introduced by a separator. Unreadable files are skipped and reported, and the metadata of the base document is kept.
- CI on Linux and Windows, plus a test run inside a read-only Linux container. A NuGet package is published when a tag is pushed.

QuestPDF compatibility:
- The full Material `Colors` palette and every QuestPDF `PageSizes` name, with exact ISO/ANSI sizes.
- `Color` struct converting to and from `string` and `uint` (`FromRGB`, `FromARGB`, `FromHex`, `WithAlpha`); every colour parameter accepts `#RGB`, `#ARGB`, `#RRGGBB` and `#AARRGGBB`, with surrounding whitespace trimmed.
- Source-compatibility shims: `Settings` (accepted and ignored except `CheckIfAllTextGlyphsAreAvailable`) and `LicenseType`, `DocumentSettings.Default`, `WithSettings`/`GetSettings`, `GeneratePdf(string path)`, nullable `CreationDate`/`ModifiedDate`.
- QuestPDF parameter names on `LineHorizontal`/`LineVertical` (`thickness`), `RelativeColumn`/`ConstantColumn` (`width`), `Image(Stream)` (`fileStream`), `FontColor` (`color`) and `LineHeight` (`factor`), so named arguments port unchanged.
- `docs/porting-from-questpdf.md`: namespace mapping, behaviour differences, signature mismatches and unsupported members.
- `DocumentLayoutException`, `DocumentComposeException` and the new `DocumentDrawingException` live in `MoretusPDF.Drawing.Exceptions`, like QuestPDF's, so ported `catch` blocks compile.
- `MoretusPDF.Helpers.Fonts`: QuestPDF's family name constants (`Fonts.Arial`, `Fonts.Lato`…).
- `Settings.CheckIfAllTextGlyphsAreAvailable` is honoured: when true, a character that no registered font has fails the generation with `DocumentDrawingException` instead of printing an empty box. It defaults to false.

Layout:
- `Row.AutoItem`, as wide as its content.
- Tables: `RowSpan`, explicit `Row(n)`/`Column(n)` placement, a `Footer` repeated on every page the table spans, `ExtendLastCellsToTableBottom`.
- Pagination: `PageBreak`, `EnsureSpace`, `ShowEntire`, `ShowOnce`, `SkipOnce`, `ShowIf`.
- Sizing: `Extend`, `ExtendHorizontal`, `ExtendVertical`, `Unconstrained`, `AspectRatio`.
- Transforms: `Rotate(angle)`, `RotateLeft`, `RotateRight`, `Scale`, `ScaleHorizontal`, `ScaleVertical`, `FlipHorizontal`, `FlipVertical`, `TranslateX`, `TranslateY`.
- A paragraph split over pages resumes at the exact character where it stopped and is laid out in linear time; a word wider than the line is cut between glyphs as it is read.

Typography:
- Fonts: CFF `.otf` faces (embedded as CIDFontType0 with FontFile3) and `.ttc`/`.otc` collections, besides TrueType.
- Per-character font fallback: `FontFamily(params string[])`, then the registered fonts in registration order.
- Kerning from GPOS pair adjustments and the legacy `kern` table, identical in measurement and drawing (TJ adjustments), across spaces and across break points where the line does not break.
- Font weights: `FontWeight`, `Weight`, `Thin` … `ExtraBlack`, with CSS font matching; bold is synthesized only for a weight of 600 or more when the closest registered face is lighter than 600.
- Justified text, paragraph spacing and first-line indentation.
- Span styles: underline, strikethrough, background colour, letter spacing, superscript and subscript. `TextStyle` has value equality.
- Line breaks after hyphens, at soft hyphens (hyphen shown only where the line breaks) and at zero-width spaces; no-break spaces never break; a hyphen-minus never breaks before a digit (UAX #14 LB25).
- Hyperlinks: `TextDescriptor.Hyperlink` and `IContainer.Hyperlink` write `/Link` annotations with `/URI` actions, page by page. A container link has its content's measured size and is placed where the content is drawn, following translated, rotated, scaled and flipped content whether the transform is inside or outside the link.
- `CurrentPageNumber().Format(...)` and `TotalPages().Format(...)`.

Images and colours:
- JPEG images (baseline and progressive; grayscale, RGB and CMYK, including Adobe inverted CMYK) embedded unchanged with DCTDecode, with the EXIF orientation applied.
- Adam7-interlaced PNG; 16-bit PNG written with 16 bits per component.
- Shared images `MoretusPDF.Infrastructure.Image` (`FromBinaryData`, `FromFile`, `FromStream`) and `container.Image(Image)`; `UseOriginalImage`, `WithRasterDpi` and `WithCompressionQuality` accepted for compatibility.
- Content-hash deduplication: identical image content (soft masks included) is written once per document.
- Partial transparency for `#AARRGGBB` colours on fills, borders, lines and text, through ExtGState opacity with deterministic names.

Existing PDFs:
- `PdfPage` honours the template's `/Rotate` (inherited too) and a crop box with a non-zero origin.
- Merge keeps the base document's bookmarks and named destinations, adds one bookmark per named group, combines optional content layers with their default visibility, copies a page listed twice in a page tree twice, and resolves each document's named destinations in that document only.
- Repairs that qpdf and PDFium also make: a stream `/Length` that is wrong or points to a missing object, a missing trailer.
- A damaged compressed stream is judged the way viewers draw it: a page is skipped only when none of its content decodes.

Verification:
- Every PDF generated by the test suite is validated strictly: PdfPig with lenient parsing off, byte-level checks (header, xref offsets, `/Size`, references, exact stream `/Length`, complete FlateDecode data with Adler-32, Type0 fonts with ToUnicode, no clock dates) and `qpdf --check` (required in CI).
- Visual regression goldens rendered with PDFium (PDFtoImage).
- Seeded fuzzers: random layouts over the whole public API (every token printed once and in order, glyphs on the page, byte-identical output, strict validation) and merges over seven corpus families.
- A corpus of real-world federal PDFs (NIST, NASA, USGS, IRS forms) and synthetic edge cases, each with a verdict checked against qpdf and PDFium.
- CI coverage threshold: 92% of lines and 79% of branches of the library.

### Changed

- The image format is detected from the content in every `Image` overload. Unsupported formats throw a `NotSupportedException` that names the format.
- `IDocument.Compose` runs once per generation, as in QuestPDF: the element tree is reset between the layout passes instead of being composed again for each pass. A forward-only row source (a `DbDataReader`, a CSV reader) or a counter kept in the document now renders all its rows, numbered from 1; before, Compose ran two to four times, so such documents silently lost or renumbered content.
- `Image(Stream)` rewinds a seekable stream after reading, and reads a non-seekable stream once.
- A document lays out once when nothing in it prints `TotalPages`; before, every document was laid out twice. With the text engine's lower allocations (shaping on stack buffers, shared space and hyphen glyphs, cached font sets, faster number formatting), the 300-page text report of the performance review went from 745 ms / 882 MB to 315 ms / 183 MB (main: 286 ms / 234 MB). The output bytes are unchanged.
- A glyph wider than its box makes the text return to the next page (and fails with `DocumentLayoutException` if it never fits), as in QuestPDF, instead of overflowing.

### Fixed

- Characters that a font draws with the same glyph (U+0020 and U+00A0, `-` and U+2011, U+00B5 and U+03BC, U+2126 and U+03A9) each extract as themselves: the second character gets its own code, mapped to the same glyph by an embedded encoding CMap. Before, every occurrence extracted as whichever of them came first in the document.
- A `PdfPage` template is identified by its content, like images: the same template passed as a fresh array for each page set (for example `PdfPage(File.ReadAllBytes(path))` in the page lambda) is embedded once and gives the same bytes as one shared array, instead of being embedded once per page set.
- Font family names are case-insensitive for every face: faces registered under another casing of a family name are no longer ignored, so the face chosen no longer depends on the order in which spellings were registered.
- Damaged PNGs (truncated data, bad dimensions, zlib errors, preset dictionary, out-of-range palette index) throw `InvalidDataException` or `NotSupportedException` instead of index or zlib exceptions. Images over 30 000 px per side are refused before decompression. JPEGs without a scan are rejected.
- An empty FlateDecode stream is written as a valid zlib stream on .NET 10 too (its `ZLibStream` writes nothing for empty input).

[Unreleased]: https://github.com/Atypical-Consulting/MoretusPDF/compare/v0.1.0...HEAD
[0.1.0]: https://github.com/Atypical-Consulting/MoretusPDF/releases/tag/v0.1.0
