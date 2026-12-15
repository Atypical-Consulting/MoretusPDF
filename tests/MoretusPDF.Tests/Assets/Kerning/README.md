# Kerning oracles

`*.kern.txt` list, for every ordered pair of characters of U+0021-U+007E and U+00C0-U+00FF mapped by
the font, how far HarfBuzz (uharfbuzz, Apache-2.0, used as a tool only) moves the second glyph
when shaping the pair with only the `kern` feature on, in font units. Pairs not listed are not kerned.
Format: `LEFT RIGHT VALUE` (hex code points, signed decimal). Generated with `make_oracle.py` from
the fonts in `../Fonts` (same licences as those fonts):

| File | Font | Kerning source exercised |
|---|---|---|
| `Roboto-Regular.kern.txt`, `Roboto-Black.kern.txt` | Roboto 2.138 | GPOS lookup type 2, formats 1 and 2 |
| `SourceSans3-Regular.kern.txt` | Source Sans 3 3.052R (.otf) | GPOS extension lookup (type 9) wrapping type 2 |
| `DejaVuSans.kern.txt` | DejaVu Sans 2.37 | GPOS lookup type 2 |
| `DejaVuSans-kern-table.kern.txt` | DejaVu Sans 2.37 with its GPOS table tag renamed `XPOS` (`--hide-gpos`) | legacy `kern` table, format 0 |
