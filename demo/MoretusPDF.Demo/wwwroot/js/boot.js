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

// The interface language: French under fr/, Dutch under nl/ (the first segment after the base, e.g. /MoretusPDF/fr/merge),
// English otherwise. Program.cs reads the same URL and sets the .NET culture, which is what makes Blazor fetch the
// French or Dutch satellite assembly; English passes no culture and fetches none.
const basePath = new URL(document.baseURI).pathname;
const relativePath = location.pathname.startsWith(basePath) ? location.pathname.slice(basePath.length) : '';
// The router ignores case (/FR/merge is the Merge page), so the prefix does too, as UiLanguages.FromPath does.
const language = ['fr', 'nl'].find(code => relativePath.split('/')[0].toLowerCase() === code);

// A visitor who picked French or Dutch (the switcher or the suggestion, stored under the key js/shell.js uses) and comes
// back to the bare home page gets the home page in that language, without an extra history entry. Only "/": every
// other URL, an English one included, is shown in its own language. Crawlers store nothing and are never redirected.
const stored = storedLanguage();
if (relativePath === '' && (stored === 'fr' || stored === 'nl')) {
    location.replace(`${basePath}${stored}/${location.search}${location.hash}`);
} else {
    await start();
}

function storedLanguage() {
    try {
        return localStorage.getItem('moretus.lang');
    } catch {
        return null;
    }
}

async function start() {
    // The French and Dutch pages are written with their lang; 404.html, served for any unknown path (/fr/zzz too), is
    // English. Components/SiteHead.razor keeps it in step from here on.
    document.documentElement.lang = language ?? 'en';

    await Blazor.start({
        ...(language ? { applicationCulture: language } : {}),
        loadBootResource(type, name, defaultUri, integrity) {
            if (skipped.has(type) || location.hostname === 'localhost') {
                return undefined;
            }
            return loadBrotli(type, defaultUri, integrity);
        },
    });

    // The page's static head tags (description, canonical, og:url...) were written by the publish for the route this
    // file serves. The app now renders its own for the current route (Components/SiteHead.razor) and keeps them in step
    // on every navigation: drop the static ones, so the head never holds two canonical URLs.
    for (const tag of document.querySelectorAll('head [data-site-head]')) {
        tag.remove();
    }

    // The offline cache, once the boot downloads are done (js/pwa.js).
    import('./pwa.js');
}
