// The offline cache of MoretusPDF Studio. The publish writes this file as service-worker.js, the build's "Manifest
// version" on its first line (MoretusPDF.Demo.csproj, ServiceWorker item), so every deploy that changes a file is a
// new worker; js/pwa.js registers it once the app has started and offers a reload when a new one is waiting.
//
// What is cached, and how:
// - At install, the build's boot set: every route's page in every language (from sitemap.xml: merge, fr/merge,
//   nl/merge...), the files index.html loads, and the assemblies of the boot manifest. In .NET 10 and later that
//   manifest is the JSON block inside dotnet.<hash>.js, named by the page's import map. The assemblies and
//   dotnet.native.wasm are cached as the .br files js/boot.js decodes, and so are the French and Dutch satellite
//   assemblies (the manifest's satelliteResources: _framework/fr/..., _framework/nl/...): the app cannot start in a
//   language whose satellite fails to load, so every language starts offline, visited or not. Lazy assemblies
//   (PdfPig, CodePages, Markdig), fonts and other modules are not: they are cached the first time the app fetches
//   them, and js/pwa.js hands over what the first visit loaded before this worker existed.
// - Pages: network first, so a deploy is live on the next load; offline, the route's cached page, or the home page of
//   the path's language for any other path in scope (fr/index.html under fr/, nl/index.html under nl/, index.html
//   elsewhere; the app routes it). 404.html is never cached.
// - _framework files whose name carries a content hash, satellites in their culture's folder included: cache first
//   (the name changes when the content does).
// - Everything else in scope: network first, the cache when offline. The site can never be pinned to an old build
//   while online: the only stale thing is this worker, and browsers re-fetch it on every navigation (updateViaCache).
//
// Kill switch: set killSwitch to true and deploy. Every browser that checks for an update installs this worker, which
// then deletes the caches, unregisters itself and leaves every request to the network. Set it back to false (or
// replace the worker) once the cause is fixed.
const killSwitch = false;

self.importScripts('./service-worker-assets.js');

const prefix = 'moretus-studio-';
const cacheName = prefix + self.assetsManifest.version;
const scope = new URL(self.registration.scope);

/** A URL this worker serves: same origin, under the site's path (/MoretusPDF/ on GitHub Pages). */
const inScope = url => url.origin === scope.origin && url.pathname.startsWith(scope.pathname);

/**
 * A file named after its own content (dotnet.jo2fozt6ml.js, MoretusPDF.x9miynqxog.wasm.br, and a culture's satellite
 * fr/MoretusPDF.Demo.resources.x9miynqxog.wasm): safe to serve from any cache.
 */
const fingerprinted = url => /\/_framework\/(?:[a-z]{2,3}(?:-[A-Za-z0-9]+)*\/)?[^/]+\.[0-9a-z]{10}\.(?:js|wasm|dat)(?:\.br)?$/.test(url.pathname);

/** The interface languages with a folder of their own (js/boot.js and Program.cs read the same first segment, in any case). */
const languages = ['fr', 'nl'];

/** The home page of a page's language, as the boot set caches it: <scope>fr/, <scope>nl/, else <scope>. */
function languageHome(url) {
    const language = languages.find(code => url.pathname.toLowerCase().startsWith(`${scope.pathname.toLowerCase()}${code}/`));
    return language ? new URL(`${language}/`, scope).href : scope.href;
}

const ownCaches = async () => (await caches.keys()).filter(name => name.startsWith(prefix));

async function fetchOk(url, cache) {
    const response = await fetch(url, { cache });
    if (!response.ok) {
        throw new Error(`${url} answered ${response.status}`);
    }
    return response;
}

/** Caches one URL: from a previous build's cache when its name says it is the same content, else from the network. */
async function store(cache, url, previous) {
    if (await cache.match(url)) {
        return;
    }
    if (fingerprinted(new URL(url))) {
        for (const old of previous) {
            const hit = await old.match(url);
            if (hit) {
                return cache.put(url, hit);
            }
        }
        return cache.put(url, await fetchOk(url, 'default'));
    }
    return cache.put(url, await fetchOk(url, 'no-cache'));
}

/** The boot set of the build being served, read from its own files: no list to keep in step by hand. */
async function bootSet() {
    const html = await (await fetchOk(scope.href, 'no-cache')).text();
    const urls = new Set([scope.href, new URL('js/brotli/decode.min.js', scope).href, new URL('js/pwa.js', scope).href]);

    // The other routes' pages. The sitemap holds the public URLs; the first one is the site's root.
    try {
        const sitemap = await (await fetchOk(new URL('sitemap.xml', scope).href, 'no-cache')).text();
        const locs = [...sitemap.matchAll(/<loc>([^<]+)<\/loc>/g)].map(match => match[1]);
        for (const loc of locs) {
            urls.add(new URL(loc.slice(locs[0].length), scope).href);
        }
    } catch {
        // No sitemap: the start page only; the other routes fall back to it offline.
    }

    // What the page loads itself: scripts, stylesheets, icons, the manifest, the import map.
    for (const [, href] of html.matchAll(/<(?:script|link)\b[^>]*?\b(?:src|href)="([^"]+)"/g)) {
        const url = new URL(href, scope);
        if (inScope(url) && !url.pathname.endsWith('.html') && !url.pathname.endsWith('/')) {
            urls.add(url.href);
        }
    }
    const importMap = /<script type="importmap">([\s\S]*?)<\/script>/.exec(html);
    const imports = importMap ? JSON.parse(importMap[1]).imports ?? {} : {};
    for (const url of Object.values(imports)) {
        urls.add(new URL(url, scope).href);
    }

    // The assemblies the runtime loads at start, from the boot manifest inside dotnet.js.
    const dotnet = imports['./_framework/dotnet.js'];
    if (!dotnet) {
        throw new Error('index.html has no import map entry for dotnet.js');
    }
    const source = await (await fetchOk(new URL(dotnet, scope).href, 'default')).text();
    const json = /\/\*json-start\*\/([\s\S]*?)\/\*json-end\*\//.exec(source);
    if (!json) {
        throw new Error('dotnet.js holds no boot manifest');
    }
    const { resources } = JSON.parse(json[1]);
    for (const group of ['coreAssembly', 'assembly', 'wasmNative']) {
        for (const { name } of resources[group] ?? []) {
            urls.add(new URL(`_framework/${name}.br`, scope).href);
        }
    }
    // Each culture's satellite assemblies, in its own folder: { "fr": [{ name }], "nl": [...] }.
    for (const [culture, assets] of Object.entries(resources.satelliteResources ?? {})) {
        for (const { name } of assets) {
            urls.add(new URL(`_framework/${culture}/${name}.br`, scope).href);
        }
    }
    for (const group of ['jsModuleNative', 'jsModuleRuntime']) {
        for (const { name } of resources[group] ?? []) {
            urls.add(new URL(`_framework/${name}`, scope).href);
        }
    }
    return [...urls];
}

async function install() {
    const cache = await caches.open(cacheName);
    const previous = await Promise.all((await ownCaches()).filter(name => name !== cacheName).map(name => caches.open(name)));
    const urls = await bootSet();
    await Promise.all(urls.map(url => store(cache, url, previous)));
}

/** Caches a response the app just got, without holding the response back. */
function keep(event, response) {
    if (response.ok && response.type === 'basic') {
        event.waitUntil(caches.open(cacheName).then(cache => cache.put(event.request, response.clone())));
    }
    return response;
}

async function page(event) {
    try {
        // A deep link answers 404.html with a 404 status: keep() leaves it out, so it never stands in for a route.
        return keep(event, await fetch(event.request));
    } catch (error) {
        const cache = await caches.open(cacheName);
        const cached = (await cache.match(event.request, { ignoreSearch: true }))
            ?? (await cache.match(languageHome(new URL(event.request.url))))
            ?? (await cache.match(scope.href));
        if (cached) {
            return cached;
        }
        throw error;
    }
}

async function cacheFirst(event) {
    const cached = await caches.match(event.request, { cacheName });
    return cached ?? keep(event, await fetch(event.request));
}

async function networkFirst(event) {
    try {
        return keep(event, await fetch(event.request));
    } catch (error) {
        const cached = await caches.match(event.request, { cacheName });
        if (cached) {
            return cached;
        }
        throw error;
    }
}

/** Caches what the page loaded before this worker controlled it (from js/pwa.js): fonts, modules, lazy assemblies. */
async function cacheLoaded(urls) {
    const cache = await caches.open(cacheName);
    await Promise.allSettled(urls.map(async href => {
        const url = new URL(href);
        if (!inScope(url) || url.pathname.endsWith('.html') || (await cache.match(url.href))) {
            return;
        }
        const response = await fetch(url.href);
        if (response.ok && response.type === 'basic') {
            await cache.put(url.href, response);
        }
    }));
}

self.addEventListener('install', event => {
    if (killSwitch) {
        self.skipWaiting();
        return;
    }
    event.waitUntil(install());
});

self.addEventListener('activate', event => event.waitUntil((async () => {
    for (const name of await ownCaches()) {
        if (killSwitch || name !== cacheName) {
            await caches.delete(name);
        }
    }
    if (killSwitch) {
        await self.registration.unregister();
        return;
    }
    // The first visit: take over its page now, so what it fetches from here on is cached as it goes.
    await self.clients.claim();
})()));

self.addEventListener('message', event => {
    if (event.data?.type === 'skip-waiting') {
        // Only when the visitor asked for it (the update toast): the page reloads right after.
        self.skipWaiting();
    } else if (event.data?.type === 'cache-loaded' && !killSwitch) {
        event.waitUntil(cacheLoaded(event.data.urls ?? []).then(() => event.ports[0]?.postMessage('done')));
    }
});

if (!killSwitch) {
    self.addEventListener('fetch', event => {
        const { request } = event;
        const url = new URL(request.url);
        if (request.method !== 'GET' || !inScope(url) || request.headers.has('range')) {
            return;
        }
        if (request.mode === 'navigate') {
            event.respondWith(page(event));
        } else if (fingerprinted(url)) {
            event.respondWith(cacheFirst(event));
        } else {
            event.respondWith(networkFirst(event));
        }
    });
}
