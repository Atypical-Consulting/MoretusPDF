# Real-world PDF corpus

These files exercise the parts of the PDF format that third-party tools produce and that a homemade library tends to get wrong.

| File | Source | Exercises |
|---|---|---|
| `f1040.pdf` | IRS Form 1040, https://www.irs.gov/pub/irs-pdf/f1040.pdf | object streams, xref stream, AcroForm |
| `fw4.pdf` | IRS Form W-4, https://www.irs.gov/pub/irs-pdf/fw4.pdf | 3 incremental updates, xref streams |
| `fw9.pdf` | IRS Form W-9, https://www.irs.gov/pub/irs-pdf/fw9.pdf | incremental updates; vector background template |
| `faa-airport-diagram.pdf` | FAA d-TPP cycle 2613, chart 00375AD, https://aeronav.faa.gov/d-tpp/2613/00375ad.pdf | aeronautical chart produced by Aspose.PDF 19.11, linearized |
| `encrypted-aes256-nouserpw.pdf` | `faa-airport-diagram.pdf` re-saved with qpdf (pikepdf) | AES-256 (R6), owner password only |
| `encrypted-rc4-nouserpw.pdf` | same | RC4-128 (R3), owner password only |
| `encrypted-userpw.pdf` | same | user password required, so it must be skipped |
| `nist-tn2250-optional-content.pdf` | NIST Technical Note 2250 (J. C. Wu, J. M. Libert, NIST, 2023), https://nvlpubs.nist.gov/nistpubs/TechnicalNotes/NIST.TN.2250.pdf | optional content (an OCG "Watermark" in `/OCProperties`), PDF 1.6, xref streams, Adobe PDF Library |
| `nasa-tm-2002-211805-pdf13.pdf` | NASA/TM-2002-211805 (G. Kopasakis, J. C. DeLaat, NASA Glenn), https://ntrs.nasa.gov/citations/20020084981 | PDF 1.3, classic xref table, Acrobat Distiller 4.05 for Macintosh, linearized |
| `nasa-tm-2002-211897-type3.pdf` | NASA/TM-2002-211897/REV1 (B. H. Kenny, NASA Glenn; P. E. Kascak, University of Toledo), https://ntrs.nasa.gov/citations/20030016686 | a Type3 font (page 6), PDF 1.6, Distiller 4.05 for Windows |
| `usgs-fs-192-97-pdf12.pdf` | USGS Fact Sheet 192-97, https://pubs.usgs.gov/fs/0192-97/report.pdf | PDF 1.2 from Adobe Illustrator 7.0, classic xref, TrueType and Type1 fonts |
| `usgs-fs-190-95-scanned.pdf` | USGS Fact Sheet 190-95, https://pubs.usgs.gov/fs/1995/0190/report.pdf | scanned page images with an OCR text layer |

These are works of the US federal government and are in the public domain (17 U.S.C. § 105). NTRS records the copyright determination of the NASA reports as "GOV_PUBLIC_USE_PERMITTED" (211805) and "PUBLIC_USE_PERMITTED" (211897, published by NASA with a university co-author; distribution "PUBLIC"). Downloaded on 2026-12-15.

FAA d-TPP approach plates were checked for optional content (nine plates of cycle 2613): none has `/OCProperties`, so the NIST report stands in for a real file with layers. The encrypted variants were made with:

```python
pikepdf.open(src).save(out, encryption=pikepdf.Encryption(owner="owner-secret", user="", R=6))
```

The tests also build damaged inputs (truncated files, flipped bytes, non-PDF data) from these files at run time.

## Synthetic edge cases (`Synthetic/`)

`Synthetic/generate.py` builds these files (`python -I generate.py`, with pikepdf for the encrypted ones). They are original works made for this project and released under the project's MIT licence. Every page draws the marker `<case> p<N>` in Helvetica.

The expected verdicts are in `PdfOpsCorpusTests`. "qpdf" is `pikepdf.open` (qpdf 12) and "PDFium" is pypdfium2, both used only as oracles while building the corpus, never as test dependencies.

| File | Defect | qpdf | PDFium | MoretusPDF |
|---|---|---|---|---|
| `pdf20-header.pdf` | `%PDF-2.0` header | 2 pages | 2 pages | readable, 2 |
| `pdf13-classic.pdf` | `%PDF-1.3`, classic xref | 2 pages | 2 pages | readable, 2 |
| `xref-wrong-offsets.pdf` | every xref offset 7 bytes off | 2 pages (repairs) | 2 pages | readable, 2 |
| `no-startxref.pdf` | xref table and trailer, no `startxref` | 2 pages (repairs) | 2 pages | readable, 2 |
| `no-xref-no-startxref.pdf` | trailer only, no xref, no `startxref` | 2 pages (repairs) | 2 pages | readable, 2 |
| `no-trailer.pdf` | body only: no xref, trailer or `startxref` | 2 pages (repairs) | fails | readable, 2 (a trailer pointing at the catalog is synthesized) |
| `garbage-before-header.pdf` | mail headers before `%PDF` | 2 pages | 2 pages | readable, 2 |
| `stream-length-short.pdf` | content `/Length` 20 bytes short | 1 page (repairs) | 1 page | readable, 1 |
| `stream-length-long.pdf` | content `/Length` past the end of the file | 1 page (repairs) | 1 page | readable, 1 (length rewritten in place) |
| `dangling-references.pdf` | annotation, image and indirect `/Length` pointing at missing objects | 1 page (warnings) | 1 page | readable, 1 |
| `pagetree-cyclic.pdf` | a `/Kids` entry points back at the root | fails (loop detected) | 2 pages | readable, 2 (cycle skipped) |
| `pagetree-inherited.pdf` | MediaBox, Resources, Rotate on an intermediate node; `/Kids` is an indirect array | 2 pages | 2 pages | readable, 2 |
| `contents-array.pdf` | `/Contents` array splitting one text object across 3 streams | 1 page | 1 page | readable, 1 |
| `page-without-contents.pdf` | page 2 has no `/Contents`, page 3 no `/Resources` | 3 pages (warnings) | 3 pages | readable, 3 |
| `filter-lzw.pdf`, `filter-ascii85.pdf`, `filter-runlength.pdf`, `filter-chain.pdf` | content filters LZW, ASCII85, RunLength, ASCII85+Flate | 1 page | 1 page | readable, 1 |
| `filter-flate-corrupt.pdf` | content stream is not deflate data | decode error | blank page | **unreadable** (page content lost) |
| `zero-pages.pdf` | empty page tree | 0 pages | fails | **unreadable** |
| `count-too-high.pdf` | `/Count 3`, 2 kids | 2 pages | fails on page 3 | readable, 2 (all content present) |
| `count-too-low.pdf` | `/Count 1`, 2 kids | 2 pages | 1 page | readable, 2 |
| `kid-missing.pdf` | `/Kids` references a missing object | 1 page (drops it) | fails on page 2 | **unreadable** (a page would be silently lost) |
| `hybrid-xrefstm.pdf` | Word-style hybrid file: page and font only in the `/XRefStm` stream | 1 page | fails | readable, 1 |
| `objstm-extends.pdf` | object stream with `/Extends`, xref stream only | 1 page | 1 page | readable, 1 |
| `encrypted-aes128-nouserpw.pdf`, `encrypted-rc4-40-nouserpw.pdf` | owner password only, AES-128 (R4) and RC4-40 (R2) | 2 pages | 2 pages | readable, 2 |
| `encrypted-aes128-userpw.pdf`, `encrypted-rc4-40-userpw.pdf` | user password required | password | password | **unreadable** |
