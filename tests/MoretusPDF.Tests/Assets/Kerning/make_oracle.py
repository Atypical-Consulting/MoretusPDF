"""Writes the HarfBuzz kerning oracle of a font: for every ordered pair of characters in
U+0021-U+007E and U+00C0-U+00FF that the font maps, how far HarfBuzz moves the second glyph
from its nominal position with only the 'kern' feature on (font units). Only non-zero pairs are listed.
Run: python -I make_oracle.py <font> <output> [--hide-gpos]   (needs uharfbuzz and fontTools).
--hide-gpos renames the GPOS table tag to 'XPOS' first, exactly like the C# test does, so that
the legacy 'kern' table is what gets applied."""
import sys
import uharfbuzz as hb
from fontTools.ttLib import TTFont

path, output = sys.argv[1], sys.argv[2]
data = bytearray(open(path, "rb").read())
if "--hide-gpos" in sys.argv:
    count = int.from_bytes(data[4:6], "big")
    for i in range(count):
        record = 12 + i * 16
        if data[record:record + 4] == b"GPOS":
            data[record:record + 4] = b"XPOS"
font = hb.Font(hb.Face(hb.Blob(bytes(data))))
tt = TTFont(path)
cmap = tt.getBestCmap()
order = tt.getGlyphOrder()
hmtx = tt["hmtx"]
chars = [c for c in list(range(0x21, 0x7F)) + list(range(0xC0, 0x100)) if c in cmap]
off = {f: False for f in ("liga", "clig", "calt", "ccmp", "locl", "rlig", "mark", "mkmk", "rclt")}
lines = []
for left in chars:
    for right in chars:
        buffer = hb.Buffer()
        buffer.add_codepoints([left, right])
        buffer.direction = "ltr"
        buffer.script = "Latn"
        buffer.language = "en"
        hb.shape(font, buffer, dict(off, kern=True))
        glyphs = [order[i.codepoint] for i in buffer.glyph_infos]
        if glyphs != [cmap[left], cmap[right]]:
            raise SystemExit(f"substitution on U+{left:04X} U+{right:04X}")
        first, second = buffer.glyph_positions
        # HarfBuzz splits legacy 'kern' table values between the two glyphs (advance of the first,
        # advance and offset of the second); the kerning is how far the second glyph moved.
        if first.x_offset or second.x_advance - hmtx[glyphs[1]][0] != second.x_offset:
            raise SystemExit(f"unexpected positioning on U+{left:04X} U+{right:04X}")
        delta = first.x_advance - hmtx[glyphs[0]][0] + second.x_offset
        if delta:
            lines.append(f"{left:04X} {right:04X} {delta}")
with open(output, "w") as f:
    f.write("\n".join(lines) + "\n")
print(output, len(chars), "chars,", len(lines), "kerned pairs")
