"""Builds the synthetic edge-case PDFs of this folder (run: python -I generate.py).

Every file draws, on each page, the marker "<case> p<N>" in Helvetica so tests can prove the text
survives a merge. Most files are written byte by byte to reach exact structural defects; the
encrypted ones go through pikepdf (qpdf). Output is committed; this script documents provenance.
Encrypted files embed random salts, so re-running changes their bytes (not their meaning).
"""

import base64
import os
import sys
import zlib

HERE = os.path.dirname(os.path.abspath(__file__))
FONT = b"<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"


def text(case, page):
    return b"BT /F1 18 Tf 72 700 Td (" + f"{case} p{page}".encode() + b") Tj ET\n"


def stream(data, extra=b"", length=None):
    n = len(data) if length is None else length
    return b"<< /Length %d%s >>\nstream\n" % (n, extra) + data + b"\nendstream"


def body(objects, header=b"%PDF-1.7"):
    """objects: {num: bytes}. Returns (bytes, {num: offset})."""
    out = bytearray(header + b"\n%\xe2\xe3\xcf\xd3\n")
    offsets = {}
    for num in sorted(objects):
        offsets[num] = len(out)
        out += b"%d 0 obj\n" % num + objects[num] + b"\nendobj\n"
    return out, offsets


def table(offsets, size, shift=0):
    rows = [b"0000000000 65535 f\r\n"]
    for num in range(1, size):
        if num in offsets:
            rows.append(b"%010d 00000 n\r\n" % (offsets[num] + shift))
        else:
            rows.append(b"0000000000 65535 f\r\n")
    return b"xref\n0 %d\n" % size + b"".join(rows)


def classic(objects, header=b"%PDF-1.7", shift=0, trailer_extra=b"", startxref=True, xref=True):
    out, offsets = body(objects, header)
    size = max(objects) + 1
    position = len(out)
    if xref:
        out += table(offsets, size, shift)
    out += b"trailer\n<< /Size %d /Root 1 0 R%s >>\n" % (size, trailer_extra)
    if startxref:
        out += b"startxref\n%d\n" % position
    out += b"%%EOF\n"
    return bytes(out)


def simple(case, pages=2, header=b"%PDF-1.7", **kwargs):
    """Catalog 1, Pages 2, font 3, then page/content pairs."""
    objects = {1: b"<< /Type /Catalog /Pages 2 0 R >>", 3: FONT}
    kids = []
    for i in range(pages):
        page, content = 4 + 2 * i, 5 + 2 * i
        kids.append(b"%d 0 R" % page)
        objects[page] = b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> >> /Contents %d 0 R >>" % content
        objects[content] = stream(text(case, i + 1))
    objects[2] = b"<< /Type /Pages /Kids [" + b" ".join(kids) + b"] /Count %d >>" % pages
    return classic(objects, header, **kwargs)


def objstm(entries):
    """Object stream body for {num: bytes}: header pairs then objects."""
    head, data = [], bytearray()
    for num, value in entries.items():
        head.append(b"%d %d" % (num, len(data)))
        data += value + b"\n"
    header = b" ".join(head) + b"\n"
    return header, bytes(header + data)


def xref_stream_rows(rows, size, extra=b""):
    """rows: {num: (type, field2, field3)} with W [1 4 2]."""
    data = bytearray()
    for num in range(size):
        kind, a, b = rows.get(num, (0, 0, 65535 if num == 0 else 0))
        data += bytes([kind]) + a.to_bytes(4, "big") + b.to_bytes(2, "big")
    return b"<< /Type /XRef /Size %d /W [1 4 2] /Root 1 0 R%s /Length %d >>\nstream\n" % (size, extra, len(data)) + bytes(data) + b"\nendstream"


def lzw_encode(data):
    """LZW as PDF's LZWDecode expects (EarlyChange 1, MSB first, starts with ClearTable)."""
    table = {bytes([i]): i for i in range(256)}
    next_code, width = 258, 9
    bits, nbits, out = 0, 0, bytearray()

    def emit(code):
        nonlocal bits, nbits
        bits = (bits << width) | code
        nbits += width
        while nbits >= 8:
            nbits -= 8
            out.append((bits >> nbits) & 0xFF)

    emit(256)
    w = b""
    for byte in data:
        wc = w + bytes([byte])
        if wc in table:
            w = wc
            continue
        emit(table[w])
        table[wc] = next_code
        next_code += 1
        if next_code + 1 >= (1 << width):  # early change
            width += 1
        w = bytes([byte])
    if w:
        emit(table[w])
    emit(257)
    if nbits:
        out.append((bits << (8 - nbits)) & 0xFF)
    return bytes(out)


def run_length(data):
    out = bytearray()
    for i in range(0, len(data), 128):
        chunk = data[i:i + 128]
        out.append(len(chunk) - 1)
        out += chunk
    out.append(128)
    return bytes(out)


def filtered(case, name, encoded, filters):
    objects = {
        1: b"<< /Type /Catalog /Pages 2 0 R >>",
        2: b"<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
        3: FONT,
        4: b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> >> /Contents 5 0 R >>",
        5: stream(encoded, b" /Filter " + filters),
    }
    return classic(objects)


def cases():
    yield "pdf20-header", simple("pdf20-header", header=b"%PDF-2.0")
    yield "pdf13-classic", simple("pdf13-classic", header=b"%PDF-1.3")
    yield "xref-wrong-offsets", simple("xref-wrong-offsets", shift=7)
    yield "no-startxref", simple("no-startxref", startxref=False)
    yield "no-xref-no-startxref", simple("no-xref-no-startxref", xref=False, startxref=False)
    garbage = b"Received: from scanner\r\nContent-Type: application/pdf\r\n\r\n"
    yield "garbage-before-header", garbage + simple("garbage-before-header")

    # Only body and %%EOF: no xref, trailer or startxref at all.
    data = simple("no-trailer")
    yield "no-trailer", data[:data.index(b"xref\n")] + b"%%EOF\n"

    # Content /Length shorter, then longer, than the data (endstream must be searched).
    for case, delta in (("stream-length-short", -20), ("stream-length-long", 4000)):
        content = text(case, 1)
        objects = {
            1: b"<< /Type /Catalog /Pages 2 0 R >>",
            2: b"<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
            3: FONT,
            4: b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> >> /Contents 5 0 R >>",
            5: stream(content, length=len(content) + delta),
        }
        yield case, classic(objects)

    # Kids of an intermediate node point back at the root: a cycle around two real pages.
    case = "pagetree-cyclic"
    yield case, classic({
        1: b"<< /Type /Catalog /Pages 2 0 R >>",
        2: b"<< /Type /Pages /Kids [4 0 R 6 0 R] /Count 2 >>",
        3: FONT,
        4: b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> >> /Contents 5 0 R >>",
        5: stream(text(case, 1)),
        6: b"<< /Type /Pages /Parent 2 0 R /Kids [7 0 R 2 0 R] /Count 1 >>",
        7: b"<< /Type /Page /Parent 6 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> >> /Contents 8 0 R >>",
        8: stream(text(case, 2)),
    })

    # MediaBox, Resources and Rotate live on an intermediate Pages node only; Kids is an indirect array.
    case = "pagetree-inherited"
    yield case, classic({
        1: b"<< /Type /Catalog /Pages 2 0 R >>",
        2: b"<< /Type /Pages /Kids [6 0 R] /Count 2 /MediaBox [0 0 300 300] >>",
        3: FONT,
        4: b"<< /Type /Page /Parent 6 0 R /Contents 5 0 R >>",
        5: stream(b"BT /F1 18 Tf 20 200 Td (" + f"{case} p1".encode() + b") Tj ET\n"),
        6: b"<< /Type /Pages /Parent 2 0 R /Kids 9 0 R /Count 2 /MediaBox [0 0 612 792] /Rotate 90 /Resources << /Font << /F1 3 0 R >> >> >>",
        7: b"<< /Type /Page /Parent 6 0 R /Contents 8 0 R >>",
        8: stream(text(case, 2)),
        9: b"[4 0 R 7 0 R]",
    })

    # Contents as an array that splits one text object across three streams.
    case = "contents-array"
    yield case, classic({
        1: b"<< /Type /Catalog /Pages 2 0 R >>",
        2: b"<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
        3: FONT,
        4: b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> >> /Contents [5 0 R 6 0 R 7 0 R] >>",
        5: stream(b"BT /F1 18 Tf"),
        6: stream(b"72 700 Td (" + f"{case} p1".encode() + b")"),
        7: stream(b"Tj ET"),
    })

    # Page 2 has no /Contents (a blank page); page 3 has no /Resources and draws only a rectangle.
    case = "page-without-contents"
    yield case, classic({
        1: b"<< /Type /Catalog /Pages 2 0 R >>",
        2: b"<< /Type /Pages /Kids [4 0 R 6 0 R 7 0 R] /Count 3 >>",
        3: FONT,
        4: b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> >> /Contents 5 0 R >>",
        5: stream(text(case, 1)),
        6: b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] >>",
        7: b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 8 0 R >>",
        8: stream(b"0 0 1 rg 72 72 200 100 re f\n"),
    })

    content = text("filter-lzw", 1)
    yield "filter-lzw", filtered("filter-lzw", "lzw", lzw_encode(content * 3), b"/LZWDecode")
    content = text("filter-ascii85", 1)
    yield "filter-ascii85", filtered("filter-ascii85", "a85", base64.a85encode(content) + b"~>", b"/ASCII85Decode")
    content = text("filter-runlength", 1)
    yield "filter-runlength", filtered("filter-runlength", "rl", run_length(content), b"/RunLengthDecode")
    content = text("filter-chain", 1)
    yield "filter-chain", filtered("filter-chain", "chain", base64.a85encode(zlib.compress(content)) + b"~>", b"[/ASCII85Decode /FlateDecode]")
    yield "filter-flate-corrupt", filtered("filter-flate-corrupt", "bad", b"x\x9c\xff\xfe\xfd this is not deflate data at all", b"/FlateDecode")

    yield "zero-pages", classic({
        1: b"<< /Type /Catalog /Pages 2 0 R >>",
        2: b"<< /Type /Pages /Kids [] /Count 0 >>",
    })

    # /Count says 3 but Kids holds 2 pages: all content is present, only the count is wrong.
    data = simple("count-too-high")
    yield "count-too-high", data.replace(b"/Count 2 >>", b"/Count 3 >>")

    # /Count says 1 but Kids holds 2 pages.
    yield "count-too-low", simple("count-too-low").replace(b"/Count 2 >>", b"/Count 1 >>")

    # References to objects that do not exist (an annotation, an image resource, an indirect
    # /Length): viewers read them as null and display the page.
    case = "dangling-references"
    content = text(case, 1)
    yield case, classic({
        1: b"<< /Type /Catalog /Pages 2 0 R >>",
        2: b"<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
        3: FONT,
        4: b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> /XObject << /Im9 98 0 R >> >> /Annots [99 0 R] /Contents [5 0 R 6 0 R] >>",
        5: stream(content),
        6: b"<< /Length 97 0 R >>\nstream\n" + b"0 0 1 rg 72 72 20 20 re f" + b"\nendstream",
    })

    # Kids references an object that does not exist: one page is lost.
    case = "kid-missing"
    yield case, classic({
        1: b"<< /Type /Catalog /Pages 2 0 R >>",
        2: b"<< /Type /Pages /Kids [4 0 R 40 0 R] /Count 2 >>",
        3: FONT,
        4: b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> >> /Contents 5 0 R >>",
        5: stream(text(case, 1)),
    })

    # Hybrid-reference file laid out like Microsoft Word's: the classic table skips page 4 and the
    # font, which live in an object stream that only the /XRefStm cross-reference stream lists.
    case = "hybrid-xrefstm"
    header, objs = objstm({3: FONT, 4: b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> >> /Contents 5 0 R >>"})
    objects = {
        1: b"<< /Type /Catalog /Pages 2 0 R >>",
        2: b"<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
        5: stream(text(case, 1)),
        6: b"<< /Type /ObjStm /N 2 /First %d /Length %d >>\nstream\n" % (len(header), len(objs)) + objs + b"\nendstream",
    }
    out, offsets = body(objects, b"%PDF-1.5")
    offsets[7] = len(out)
    rows = bytes([2]) + (6).to_bytes(4, "big") + (0).to_bytes(2, "big") + bytes([2]) + (6).to_bytes(4, "big") + (1).to_bytes(2, "big")
    out += b"7 0 obj\n<< /Type /XRef /Size 8 /Index [3 2] /W [1 4 2] /Length %d >>\nstream\n" % len(rows) + rows + b"\nendstream\nendobj\n"
    position = len(out)
    out += b"xref\n0 3\n0000000000 65535 f\r\n" + b"".join(b"%010d 00000 n\r\n" % offsets[n] for n in (1, 2))
    out += b"5 3\n" + b"".join(b"%010d 00000 n\r\n" % offsets[n] for n in (5, 6, 7))
    out += b"trailer\n<< /Size 8 /Root 1 0 R /XRefStm %d >>\nstartxref\n%d\n%%%%EOF\n" % (offsets[7], position)
    yield case, bytes(out)

    # Two object streams, the second /Extends the first; cross-reference stream only.
    case = "objstm-extends"
    h1, s1 = objstm({3: FONT})
    h2, s2 = objstm({4: b"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> >> /Contents 5 0 R >>"})
    objects = {
        1: b"<< /Type /Catalog /Pages 2 0 R >>",
        2: b"<< /Type /Pages /Kids [4 0 R] /Count 1 >>",
        5: stream(text(case, 1)),
        6: b"<< /Type /ObjStm /N 1 /First %d /Length %d >>\nstream\n" % (len(h1), len(s1)) + s1 + b"\nendstream",
        7: b"<< /Type /ObjStm /N 1 /First %d /Extends 6 0 R /Length %d >>\nstream\n" % (len(h2), len(s2)) + s2 + b"\nendstream",
    }
    out, offsets = body(objects, b"%PDF-1.5")
    offsets[8] = len(out)
    rows = {n: (1, off, 0) for n, off in offsets.items()}
    rows[3], rows[4] = (2, 6, 0), (2, 7, 0)
    out += b"8 0 obj\n" + xref_stream_rows(rows, 9) + b"\nendobj\n"
    out += b"startxref\n%d\n%%%%EOF\n" % offsets[8]
    yield case, bytes(out)


def encrypted():
    import pikepdf  # only needed for these files

    source = os.path.join(HERE, "pdf13-classic.pdf")
    variants = {
        "encrypted-aes128-nouserpw": dict(owner="owner-secret", user="", R=4, aes=True),
        "encrypted-rc4-40-nouserpw": dict(owner="owner-secret", user="", R=2, aes=False, metadata=False),
        "encrypted-aes128-userpw": dict(owner="owner-secret", user="user-secret", R=4, aes=True),
        "encrypted-rc4-40-userpw": dict(owner="owner-secret", user="user-secret", R=2, aes=False, metadata=False),
    }
    for name, options in variants.items():
        with pikepdf.open(source) as pdf:
            pdf.save(os.path.join(HERE, name + ".pdf"), encryption=pikepdf.Encryption(**options))


if __name__ == "__main__":
    for name, data in cases():
        with open(os.path.join(HERE, name + ".pdf"), "wb") as f:
            f.write(data)
    if "--no-encryption" not in sys.argv:
        encrypted()
