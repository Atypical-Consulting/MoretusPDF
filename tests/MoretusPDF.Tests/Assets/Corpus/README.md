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

These are works of the US federal government and are in the public domain. The encrypted variants were made with:

```python
pikepdf.open(src).save(out, encryption=pikepdf.Encryption(owner="owner-secret", user="", R=6))
```

The tests also build damaged inputs (truncated files, flipped bytes, non-PDF data) from these files at run time.
