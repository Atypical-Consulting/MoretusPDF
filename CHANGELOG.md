# Changelog

All notable changes to this project are documented here.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added

- PDF writer that is fully managed and deterministic: no clock, no random identifier, and a content-addressed trailer `/ID`.
- TrueType font embedding: fonts are reduced to the glyphs used, written as CIDFontType2 with Identity-H encoding and a ToUnicode map. The font registry is safe to use from several threads.
- QuestPDF-style fluent layout API: `Document`, `IDocument`, `Page`, `Column`, `Row`, `Table` with a repeated header and `ColumnSpan`, `Text` with styled spans, `CurrentPageNumber` and `TotalPages` (two layout passes), `Image` (PNG), `LineHorizontal`/`LineVertical`, `Layers`, `ScaleToFit`, padding, border, background, alignment and size constraints.
- `PdfPage`: draws a page of an existing PDF as a vector Form XObject, for example under every page to fill in an official form.
- `PdfMerger.Merge` and `PdfMerger.IsReadable`: append groups of external PDFs, each group introduced by a separator. Unreadable files are skipped and reported, and the metadata of the base document is kept.
- Test corpus of real-world PDFs: object streams, xref streams, incremental updates and owner-password encryption.
- CI on Linux and Windows, plus a test run inside a read-only Linux container. A NuGet package is published when a tag is pushed.
