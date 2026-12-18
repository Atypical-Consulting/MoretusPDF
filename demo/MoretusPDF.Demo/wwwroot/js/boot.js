// Starts Blazor with Brotli-compressed boot resources. GitHub Pages serves the .br files the publish writes
// (by their own URL) but never negotiates Brotli, so the browser would get gzip; fetching the .br file and
// decoding it here saves about a fifth of the download. The decoder is google/brotli's decode.min.js
// (v1.2.1, MIT, see brotli/LICENSE.txt). Documented in "Host and deploy ASP.NET Core Blazor WebAssembly",
// section Compression.
import { BrotliDecode } from './brotli/decode.min.js';

// dotnet.js and its modules must stay plain URLs; the dev server (localhost) has no .br files.
const skipped = new Set(['dotnetjs', 'configuration', 'manifest']);

// No "cache: 'no-cache'" as in the documented sample: the file names carry a content hash, so the browser
// cache may serve them as Blazor's own loader lets it (a revalidation per file made a reload four times slower).
async function loadBrotli(type, defaultUri, integrity) {
    try {
        const response = await fetch(defaultUri + '.br');
        if (response.ok) {
            const bytes = BrotliDecode(new Int8Array(await response.arrayBuffer()));
            const contentType = type === 'dotnetwasm' ? 'application/wasm' : 'application/octet-stream';
            return new Response(bytes, { headers: { 'content-type': contentType } });
        }
    } catch {
        // A failed .br download or a corrupt one: fall through to the uncompressed file.
    }
    // Not published with compression, or the .br file failed: the uncompressed file, checked as Blazor would.
    return fetch(defaultUri, { integrity });
}

Blazor.start({
    loadBootResource(type, name, defaultUri, integrity) {
        if (skipped.has(type) || location.hostname === 'localhost') {
            return undefined;
        }
        return loadBrotli(type, defaultUri, integrity);
    },
});
