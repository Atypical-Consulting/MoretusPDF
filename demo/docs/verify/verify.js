// Drives the PUBLISHED MoretusPDF Studio under /MoretusPDF/ with a GitHub-Pages-like server
// (/invoice serves invoice.html, unknown paths serve 404.html). Usage: node verify.js <site-root-containing-MoretusPDF> <screenshot-dir>
const http = require('http');
const fs = require('fs');
const path = require('path');
const { chromium } = require('playwright');

const root = path.resolve(process.argv[2]);
const shots = path.resolve(process.argv[3]);
fs.mkdirSync(shots, { recursive: true });
const types = { '.html': 'text/html', '.js': 'text/javascript', '.mjs': 'text/javascript', '.css': 'text/css', '.json': 'application/json',
  '.wasm': 'application/wasm', '.svg': 'image/svg+xml', '.png': 'image/png', '.ttf': 'font/ttf', '.otf': 'font/otf', '.woff2': 'font/woff2',
  '.dat': 'application/octet-stream', '.dll': 'application/octet-stream', '.pdb': 'application/octet-stream', '.txt': 'text/plain', '.xml': 'application/xml', '.md': 'text/plain', '.ico': 'image/x-icon',
  '.webmanifest': 'application/manifest+json' };

// The offline check drives the server: it records the paths it answers, goes "offline" (drops every connection, as
// a dead network would), and can serve the next deploy's worker instead of the published one (`worker` rewrites the
// text of service-worker.js and service-worker-assets.js).
const pwa = { hits: [], offline: false, worker: null };

// Resolves a path the way GitHub Pages does (measured on the live site): a file is served as is; a folder redirects
// to its trailing-slash form, which serves its index.html; "/x" serves "x.html" (/MoretusPDF/404 answers 200 with
// 404.html); anything else is a 404 with 404.html.
const isFile = file => fs.existsSync(file) && fs.statSync(file).isFile();
const server = http.createServer((req, res) => {
  const url = decodeURIComponent(req.url.split('?')[0]);
  if (pwa.offline) return req.socket.destroy();
  pwa.hits.push(url);
  const file = path.join(root, url);
  const rel = path.relative(root, file); // "/../<root>-sibling/x" passes a startsWith(root) test
  const inside = !(rel === '..' || rel.startsWith('..' + path.sep) || path.isAbsolute(rel));
  let served = null;
  if (inside && url.endsWith('/')) served = isFile(path.join(file, 'index.html')) ? path.join(file, 'index.html') : null;
  else if (inside && fs.existsSync(file) && fs.statSync(file).isDirectory()) {
    res.writeHead(301, { location: url + '/' });
    return res.end();
  } else if (inside && isFile(file)) served = file;
  else if (inside && isFile(file + '.html')) served = file + '.html';
  if (!served) {
    res.writeHead(404, { 'content-type': 'text/html' });
    return res.end(fs.readFileSync(path.join(root, 'MoretusPDF', '404.html')));
  }
  res.writeHead(200, { 'content-type': types[path.extname(served)] || 'application/octet-stream' });
  if (pwa.worker && /\/service-worker(-assets)?\.js$/.test(served)) return res.end(pwa.worker(fs.readFileSync(served, 'utf8')));
  fs.createReadStream(served).pipe(res);
});

const results = [];
const check = (name, ok, detail = '') => { results.push({ name, ok, detail }); console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail ? ' — ' + detail : ''}`); };

// What the languages checks expect, read from the app's source (this script runs from the repository): the French and
// Dutch route texts and loading-shell labels (Site/Site.i18n.targets), each language's og:locale (Site/Site.targets),
// and the resource files (Resources/**/*.resx), whose English values must not show on a French or Dutch page.
const app = path.join(__dirname, '..', '..', 'MoretusPDF.Demo');
const entities = text => text.replace(/&#x([0-9a-f]+);/gi, (_, hex) => String.fromCodePoint(parseInt(hex, 16)))
  .replace(/&#(\d+);/g, (_, dec) => String.fromCodePoint(Number(dec)))
  .replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&quot;/g, '"').replace(/&apos;/g, "'").replace(/&amp;/g, '&');
const attributes = tag => Object.fromEntries([...tag.matchAll(/(\w+)="([^"]*)"/g)].map(m => [m[1], entities(m[2])]));
const source = (() => {
  const i18n = fs.readFileSync(path.join(app, 'Site', 'Site.i18n.targets'), 'utf8');
  const targets = fs.readFileSync(path.join(app, 'Site', 'Site.targets'), 'utf8');
  const routeText = {};
  for (const [tag] of i18n.matchAll(/<SiteRouteText\b[^>]*\/>/g)) {
    const a = attributes(tag);
    routeText[a.Include] = a;
  }
  const shellText = { fr: {}, nl: {} };
  for (const [tag] of i18n.matchAll(/<SiteShellText\b[^>]*\/>/g)) {
    const a = attributes(tag);
    const [language, key] = a.Include.split(':');
    shellText[language][key] = a.Text;
  }
  const locales = Object.fromEntries([...targets.matchAll(/<SiteLanguage Include="(\w+)" Locale="(\w+)"/g)].map(m => [m[1], m[2]]));

  // A resx file: key -> { value, comment }.
  const resx = file => new Map([...fs.readFileSync(file, 'utf8').matchAll(/<data\s+name="([^"]+)"[^>]*>([\s\S]*?)<\/data>/g)].map(([, key, body]) => [key, {
    value: entities(/<value>([\s\S]*?)<\/value>/.exec(body)?.[1] ?? ''),
    comment: entities(/<comment>([\s\S]*?)<\/comment>/.exec(body)?.[1] ?? ''),
  }]));
  const walk = dir => fs.readdirSync(dir, { withFileTypes: true }).flatMap(e => (e.isDirectory() ? walk(path.join(dir, e.name)) : [path.join(dir, e.name)]));
  const resources = path.join(app, 'Resources');
  const neutral = walk(resources).filter(f => /\.resx$/.test(f) && !/\.(?:fr|nl)\.resx$/.test(f));
  // A page's file is Resources/Pages/<Page>.resx, the page being the Pages/*.razor that answers the English route. A
  // page whose texts are not in resource files yet simply has none.
  const pageOf = {};
  for (const file of fs.readdirSync(path.join(app, 'Pages')).filter(f => f.endsWith('.razor'))) {
    for (const [, route] of fs.readFileSync(path.join(app, 'Pages', file), 'utf8').matchAll(/^@page\s+"\/([^"]*)"\s*$/gm)) {
      pageOf[route] = file.replace(/\.razor$/, '');
    }
  }
  // The English strings that must not show on a page in a language: the English value of every key whose translation
  // differs, unless it is marked "keep" or equals a translated text of that language (a word both languages share).
  // Short to medium texts without placeholders: a text node is compared whole.
  const english = (language, files) => {
    const values = [];
    const translated = new Set();
    for (const file of files) {
      const translation = file.replace(/\.resx$/, `.${language}.resx`);
      if (!fs.existsSync(file) || !fs.existsSync(translation)) continue;
      const theirs = resx(translation);
      for (const { value } of theirs.values()) translated.add(normalize(value));
      for (const [key, { value, comment }] of resx(file)) {
        const text = normalize(value);
        if (/\bkeep\b/i.test(comment) || text.length < 2 || text.length > 300 || text.includes('{') || !/[A-Za-z]/.test(text)) continue;
        if (theirs.has(key) && normalize(theirs.get(key).value) !== text) values.push(text);
      }
    }
    return [...new Set(values)].filter(text => !translated.has(text));
  };
  const chrome = neutral.filter(f => !f.startsWith(path.join(resources, 'Pages') + path.sep));
  const leaks = {};
  for (const language of ['fr', 'nl']) {
    leaks[language] = {};
    for (const route of Object.keys(pageOf)) {
      const page = path.join(resources, 'Pages', `${pageOf[route]}.resx`);
      leaks[language][route] = english(language, [...chrome, page]);
    }
  }
  const toolTitles = Object.fromEntries(['en', 'fr', 'nl'].map(language => {
    const file = path.join(resources, 'Services', language === 'en' ? 'ToolCatalog.resx' : `ToolCatalog.${language}.resx`);
    return [language, Object.fromEntries([...resx(file)].filter(([key]) => key.endsWith('.Title')).map(([key, { value }]) => [key.slice(0, -'.Title'.length), value]))];
  }));
  return { routeText, shellText, locales, pageOf, leaks, toolTitles };
})();
function normalize(text) {
  return text.replace(/\s+/g, ' ').trim();
}

(async () => {
  await new Promise(r => server.listen(0, r));
  const base = `http://127.0.0.1:${server.address().port}`;
  const browser = await chromium.launch({ channel: 'chromium' }); // full Chromium: its PDF viewer renders the preview iframes
  // Clipboard access lets the highlighting check read what the Copy buttons copy.
  const context = await browser.newContext({ viewport: { width: 1440, height: 1000 }, acceptDownloads: true, permissions: ['clipboard-read', 'clipboard-write'] });
  const page = await context.newPage();
  const consoleErrors = [];
  const external = [];
  // A deep link is served by 404.html with a 404 status, exactly like GitHub Pages: Chrome logs that
  // status for the document itself. Any other 404 (an asset, a font, a script) is a real failure.
  const missing = [];
  page.on('response', r => { if (r.status() === 404 && r.request().resourceType() !== 'document') missing.push(r.url()); });
  page.on('console', m => {
    if (m.type() !== 'error') return;
    if (/status of 404/.test(m.text()) && m.location().url === page.url()) return;
    consoleErrors.push(`${page.url()}: ${m.text()}`);
  });
  page.on('pageerror', e => consoleErrors.push(`${page.url()}: ${e.message}`));
  page.on('request', r => { const u = r.url(); if (/^(https?|wss?):/.test(u) && !u.startsWith(base)) external.push(u); }); // chrome-extension:// is the built-in PDF viewer
  // PdfPig and CodePages are lazy-loaded by the router for /merge only: record every request for them.
  const lazy = [];
  page.on('request', r => { if (/\/_framework\/(UglyToad\.PdfPig|System\.Text\.Encoding\.CodePages)/.test(r.url())) lazy.push(path.basename(r.url())); });
  // Markdig is lazy-loaded by the router for /markdown-to-pdf only.
  const markdig = [];
  page.on('request', r => { if (/\/_framework\/Markdig/.test(r.url())) markdig.push(path.basename(r.url())); });
  // pdf.js and its page-thumbnail module are fetched only when a PDF is first opened for thumbnails.
  const pdfjsRequests = [];
  page.on('request', r => { if (/\/js\/(pdfjs\/|thumbnails\.js)/.test(r.url())) pdfjsRequests.push(path.basename(r.url())); });
  let mergedFile = null;
  const settle = () => page.waitForTimeout(600);
  // Every entry point shows its route's h1 before the app starts: the app is running once it has replaced the
  // loading shell, not when an h1 appears.
  const booted = (p = page) => p.waitForFunction(() => !document.querySelector('.app-loading') && document.querySelector('h1'), null, { timeout: 60000 });
  // A highlighted code block: its text content must be exactly what its Copy button copies (the raw source), and
  // the tokenizer must have produced spans of several kinds.
  const checkHighlighted = async (name, block, copy) => {
    await page.evaluate(() => navigator.clipboard.writeText(''));
    await copy.click();
    await page.waitForFunction(() => navigator.clipboard.readText().then(text => text.length > 0), null, { timeout: 10000 });
    const copied = await page.evaluate(() => navigator.clipboard.readText());
    const shown = await block.locator('code').evaluate(code => code.textContent);
    const kinds = await block.locator('code span').evaluateAll(spans => [...new Set(spans.map(span => span.className))]);
    const spans = await block.locator('code span').count();
    check(`${name}: highlighted text equals the copied source`, shown === copied && copied.length > 100, `${copied.length} chars, ${spans} token spans`);
    check(`${name}: tokens of several kinds`, spans >= 20 && kinds.length >= 5, kinds.sort().join(' '));
  };
  const step = async (name, fn) => { try { await fn(); } catch (e) { check(name, false, e.message.split('\n')[0]); } };

  // The static entry points, as a crawler or a link preview without JavaScript reads them. The routes are the
  // sitemap's: the publish writes it from the same list as the pages (demo/MoretusPDF.Demo/Site/Site.targets).
  const staticHead = {};
  let siteUrl = '';
  let routes = [];
  let allRoutes = [];
  const local = absolute => `${base}/MoretusPDF/${absolute.slice(siteUrl.length)}`;
  // The interface languages with a URL prefix (English has none), and a route's English form and its alternates.
  const languages = ['fr', 'nl'];
  const englishOf = route => route.replace(/^(?:fr|nl)\//, '');
  const inLanguage = (language, route) => (language === 'en' ? route : `${language}/${route}`);
  const alternatesOf = route => [...['en', ...languages].map(language => `${language}=${siteUrl}${inLanguage(language, route)}`), `x-default=${siteUrl}${route}`];
  await step('static entry points', async () => {
    const sitemap = await context.request.get(`${base}/MoretusPDF/sitemap.xml`);
    const sitemapText = await sitemap.text();
    const locs = [...sitemapText.matchAll(/<loc>([^<]+)<\/loc>/g)].map(m => m[1]);
    siteUrl = locs[0] ?? '';
    // Every route in English (no prefix), then in French (fr/...), then in Dutch (nl/...). The checks below that walk
    // the routes walk the English ones; the "languages" checks walk the others.
    allRoutes = locs.map(loc => loc.slice(siteUrl.length));
    routes = allRoutes.filter(route => !languages.some(language => route.startsWith(`${language}/`)));
    const english = ['', 'invoice', 'merge', 'organize', 'images-to-pdf', 'csv-to-pdf', 'labels', 'mail-merge', 'markdown-to-pdf', 'inspect', 'metadata', 'page-layout', 'page-numbers', 'watermark', 'protect', 'forms', 'sign', 'gallery'];
    check('sitemap lists every route by absolute URL', sitemap.status() === 200 && /^https:\/\/.+\/$/.test(siteUrl)
      && JSON.stringify(routes) === JSON.stringify(english)
      && JSON.stringify(allRoutes) === JSON.stringify([...english, ...languages.flatMap(language => english.map(route => `${language}/${route}`))])
      && !/lastmod/.test(sitemapText), locs.join(' '));
    // Each URL names its three languages and the default (English) as alternates, the same four for every language.
    const blocks = [...sitemapText.matchAll(/<url>([\s\S]*?)<\/url>/g)].map(m => m[1]);
    const wrongAlternates = blocks.filter(block => {
      const loc = /<loc>([^<]+)<\/loc>/.exec(block)?.[1] ?? '';
      const route = englishOf(loc.slice(siteUrl.length));
      const links = [...block.matchAll(/<xhtml:link rel="alternate" hreflang="([^"]+)" href="([^"]+)" \/>/g)].map(m => `${m[1]}=${m[2]}`);
      return JSON.stringify(links) !== JSON.stringify(alternatesOf(route));
    });
    check('sitemap names the four language alternates of every URL', blocks.length === english.length * (1 + languages.length) && wrongAlternates.length === 0
      && /xmlns:xhtml="http:\/\/www\.w3\.org\/1999\/xhtml"/.test(sitemapText), `${blocks.length} URLs; wrong: ${wrongAlternates.slice(0, 2).join(' | ')}`);
    const robots = await context.request.get(`${base}/MoretusPDF/robots.txt`);
    const robotsText = await robots.text();
    check('robots.txt allows everything and points to the sitemap', robots.status() === 200 && /^User-agent: \*$/m.test(robotsText)
      && /^Allow: \/$/m.test(robotsText) && robotsText.includes(`Sitemap: ${siteUrl}sitemap.xml`), robotsText.replace(/\n/g, ' | '));

    const noJs = await browser.newContext({ javaScriptEnabled: false, viewport: { width: 1440, height: 1000 } });
    try {
      const p = await noJs.newPage();
      const seen = { title: new Set(), description: new Set() };
      for (const route of routes) {
        const response = await p.goto(`${base}/MoretusPDF/${route}`);
        const head = await p.evaluate(() => {
          const content = selector => document.querySelector(selector)?.getAttribute('content') ?? null;
          return {
            title: document.title,
            description: content('meta[name="description"]'),
            canonical: [...document.querySelectorAll('link[rel="canonical"]')].map(l => l.getAttribute('href')),
            robots: content('meta[name="robots"]'),
            og: Object.fromEntries([...document.querySelectorAll('meta[property^="og:"]')].map(m => [m.getAttribute('property'), m.getAttribute('content')])),
            twitter: content('meta[name="twitter:card"]'),
            themeColor: content('meta[name="theme-color"]'),
            touchIcon: document.querySelector('link[rel="apple-touch-icon"]')?.getAttribute('href') ?? null,
            h1: document.querySelector('#app h1')?.textContent.trim() ?? '',
            h1Box: (({ x, y }) => ({ x, y }))(document.querySelector('#app h1')?.getBoundingClientRect() ?? {}),
            lead: document.querySelector('#app h1 + p')?.textContent.trim() ?? '',
            links: [...document.querySelectorAll('#app a[href]')].map(a => a.getAttribute('href')),
            jsonLd: [...document.querySelectorAll('script[type="application/ld+json"]')].map(s => s.textContent),
          };
        });
        const url = siteUrl + route;
        const name = `/${route}`;
        staticHead[route] = head;
        seen.title.add(head.title); seen.description.add(head.description);
        check(`${name} answers 200`, response.status() === 200, `${response.status()} ${response.headers()['content-type']}`);
        check(`${name} title and description`, head.title.length > 0 && head.title.length <= 60 && head.description?.length >= 120 && head.description.length <= 160,
          `${head.title} | ${head.description}`);
        check(`${name} canonical and og:url are its absolute URL`, head.canonical.length === 1 && head.canonical[0] === url && head.og['og:url'] === url, head.canonical.join(' '));
        check(`${name} open graph and twitter card`, head.og['og:type'] === 'website' && head.og['og:site_name'] === 'MoretusPDF Studio'
          && head.og['og:title'] === head.title && head.og['og:description'] === head.description
          && head.og['og:image'] === `${siteUrl}social-card.png` && head.og['og:image:width'] === '1280' && head.og['og:image:height'] === '640'
          && (head.og['og:image:alt'] ?? '').length > 20 && head.twitter === 'summary_large_image' && !!head.themeColor && !!head.touchIcon,
          JSON.stringify(head.og));
        check(`${name} is indexable`, head.robots === null);
        check(`${name} shows its heading and lead without JavaScript`, head.h1.length > 0 && head.lead.length > 0, `${head.h1} | ${head.lead.slice(0, 60)}…`);
        check(`${name} links to the other routes`, routes.filter(r => r !== route).every(r => head.links.includes(r)), head.links.join(' '));
        if (route === '') {
          const graph = head.jsonLd.length === 1 ? JSON.parse(head.jsonLd[0])['@graph'] : [];
          const app = graph.find(n => [].concat(n['@type']).includes('SoftwareApplication')) ?? {};
          check('/ structured data: WebSite and SoftwareApplication', graph.some(n => n['@type'] === 'WebSite' && n.url === siteUrl)
            && app.applicationCategory === 'DeveloperApplication' && app.offers?.price === '0' && /github\.com/.test(app.codeRepository ?? '') && !!app.license,
            JSON.stringify(app).slice(0, 200));
        } else {
          check(`${name} has no structured data`, head.jsonLd.length === 0);
        }
      }
      check('titles and descriptions differ per route', seen.title.size === routes.length && seen.description.size === routes.length);

      // The share image: fetchable, a PNG of the declared size.
      const image = await context.request.get(local(`${siteUrl}social-card.png`));
      const png = await image.body();
      const size = png.length >= 24 ? [png.readUInt32BE(16), png.readUInt32BE(20)] : [];
      check('og:image is fetchable at its declared size', image.status() === 200 && png.subarray(12, 16).toString() === 'IHDR'
        && size.join('x') === '1280x640' && png.length < 300 * 1024, `${size.join('x')}, ${png.length} bytes`);

      // Any other path: 404.html, with a 404 status, kept out of the index.
      for (const other of ['nothing-here', 'gallery/svg-vectors']) {
        const response = await p.goto(`${base}/MoretusPDF/${other}`);
        const robotsMeta = await p.evaluate(() => document.querySelector('meta[name="robots"]')?.getAttribute('content'));
        check(`/${other} gets 404.html, noindex`, response.status() === 404 && robotsMeta === 'noindex', `${response.status()} ${robotsMeta}`);
      }
    } finally {
      await noJs.close();
    }
  });

  // The French and Dutch entry points, and the English ones again for what the languages add: each page in its
  // language (lang, title, heading, og:locale, the loading shell), its own canonical URL and the four reciprocal
  // hreflang alternates. The expected texts are the source's: demo/MoretusPDF.Demo/Site/Site.i18n.targets.
  const languageHead = {};
  await step('languages: static entry points', async () => {
    const noJs = await browser.newContext({ javaScriptEnabled: false, viewport: { width: 1440, height: 1000 } });
    try {
      const p = await noJs.newPage();
      for (const language of ['en', ...languages]) {
        const seen = new Set();
        for (const route of routes) {
          const localized = inLanguage(language, route);
          const response = await p.goto(`${base}/MoretusPDF/${localized}`);
          const head = await p.evaluate(() => {
            const content = selector => document.querySelector(selector)?.getAttribute('content') ?? null;
            return {
              lang: document.documentElement.lang,
              title: document.title,
              description: content('meta[name="description"]'),
              canonical: [...document.querySelectorAll('link[rel="canonical"]')].map(l => l.getAttribute('href')),
              alternates: [...document.querySelectorAll('link[rel="alternate"][hreflang]')].map(l => `${l.getAttribute('hreflang')}=${l.getAttribute('href')}`),
              robots: content('meta[name="robots"]'),
              locale: content('meta[property="og:locale"]'),
              h1: document.querySelector('#app h1')?.textContent.trim() ?? '',
              h1Box: (({ x, y }) => ({ x, y }))(document.querySelector('#app h1')?.getBoundingClientRect() ?? {}),
              lead: document.querySelector('#app h1 + p')?.textContent.trim() ?? '',
              links: [...document.querySelectorAll('#app a[href]')].map(a => a.getAttribute('href')),
              shell: Object.fromEntries([...document.querySelectorAll('[data-shell]')].map(e => [e.dataset.shell, e.textContent.trim()])),
            };
          });
          languageHead[localized] = head;
          seen.add(head.title);
          const name = `/${localized}`;
          const expected = language === 'en' ? { Title: staticHead[route]?.title, Heading: staticHead[route]?.h1 } : source.routeText[`${language}:/${route}`] ?? {};
          check(`${name}: lang ${language}, its own title and heading`, response.status() === 200 && head.lang === language && !!expected.Title
            && head.title === expected.Title && head.h1 === expected.Heading && head.lead.length > 0
            && head.title.length <= 60 && head.description?.length >= 120 && head.description.length <= 160,
            `${response.status()} ${head.lang} | ${head.title} | ${head.h1}`);
          check(`${name}: one canonical, its own URL, and the four hreflang alternates`, head.canonical.length === 1 && head.canonical[0] === siteUrl + localized
            && JSON.stringify(head.alternates) === JSON.stringify(alternatesOf(route)) && head.robots === null && head.locale === source.locales[language],
            `${head.canonical.join(' ')} | ${head.alternates.join(' ')} | ${head.robots} | ${head.locale}`);
          check(`${name}: links to the other routes in its language`, routes.filter(r => r !== route).every(r => head.links.includes(inLanguage(language, r))), head.links.join(' '));
          if (language !== 'en') {
            // The loading shell (header, loading status, error and update toasts) is in the page's language before the app starts.
            const wrong = Object.entries(source.shellText[language]).filter(([key, text]) => key in head.shell && head.shell[key] !== text);
            check(`${name}: the loading shell is in its language before the app starts`, wrong.length === 0 && head.shell.loading === source.shellText[language].loading
              && head.shell.tools === source.shellText[language].tools, wrong.length ? wrong.map(([key]) => `${key}: ${head.shell[key]}`).join(' | ') : head.shell.loading);
          }
        }
        check(`${language}: every route has its own title`, seen.size === routes.length);
      }
    } finally {
      await noJs.close();
    }
  });

  // Home
  await step('home loads', async () => {
    await page.goto(`${base}/MoretusPDF/`);
    await booted();
    await settle();
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(300); await page.screenshot({ path: path.join(shots, 'home.png'), fullPage: true });
    check('home loads', true, await page.getByRole('heading', { level: 1 }).first().innerText());
    // The footer names the commit the site was built from: "main · 1234abc", linking to the full hash.
    const commit = page.locator('footer a[title^="Built from commit"]').first();
    const label = (await commit.evaluate(a => a.firstChild.textContent)).trim(); // without the sr-only suffix
    const href = await commit.getAttribute('href');
    check('footer links the build commit', /· [0-9a-f]{7}$/.test(label) && /\/commit\/[0-9a-f]{40}$/.test(href), `${label} -> ${href}`);
    await checkHighlighted('home Hello.cs', page.locator('pre[aria-label="Example C# code"]'), page.getByRole('button', { name: 'Copy the example code' }));
    await page.getByRole('button', { name: /run this code/i }).click({ timeout: 60000 });
    const stats = page.locator('[data-testid="generation-stats"]').first();
    await stats.waitFor({ timeout: 30000 });
    check('home "Run this code" generates', /\d+ ms/.test(await stats.innerText()), (await stats.innerText()).replace(/\s+/g, ' ').trim());
  });

  // The tools grid: one column per ToolCatalog category, a card per tool (demo/MoretusPDF.Demo/Services/ToolCatalog.cs).
  await step('tools grid', async () => {
    const grid = page.locator('[data-testid="tools-grid"]');
    const categories = await grid.locator('h3').allInnerTexts();
    const links = await grid.locator('a[href]').evaluateAll(as => as.map(a => a.getAttribute('href')));
    check('home tools grid is grouped by category', categories.map(c => c.toLowerCase()).join() === 'create,organize,edit,learn', categories.join(', '));
    check('home tools grid links every tool', JSON.stringify([...links].sort()) === JSON.stringify(routes.filter(r => r !== '').sort()), links.join(' '));
  });

  // The Ctrl+K palette: a modal dialog that filters by title and keywords, traps the focus, closes on Escape with the
  // focus back where it was, and opens the chosen tool with Enter (an in-app navigation).
  await step('command palette', async () => {
    const dialog = page.getByRole('dialog', { name: 'Search the tools' });
    const input = page.getByRole('combobox', { name: 'Search the tools' });
    const trigger = page.getByRole('button', { name: 'Search the tools' });
    const results = page.locator('#palette-results').getByRole('option');
    await trigger.focus();
    await page.keyboard.press('Control+k');
    await dialog.waitFor({ timeout: 10000 });
    check('Ctrl+K opens the palette with the focus in its search', await input.evaluate(el => el === document.activeElement));
    check('the palette lists every tool before a search', (await results.count()) === routes.length - 1); // every route but Home is a tool
    await input.fill('combine');
    const options = await results.allInnerTexts();
    check('typing a keyword filters the tools', options.length === 1 && /Merge PDFs/.test(options[0]), options.join(' | '));
    await input.fill('zzz');
    check('no match says so', (await results.count()) === 0 && await dialog.getByText(/No tool matches/).isVisible());
    await input.fill('pdf');
    await results.first().waitFor(); await page.waitForTimeout(500); // the modal fades in
    await page.screenshot({ path: path.join(shots, 'palette.png') });
    // A modal dialog makes the rest of the page inert: Tab cycles through the dialog, and past its last control the
    // focus may go to the browser's own UI (document.body here), never to an element of the page behind.
    let trapped = true;
    for (let i = 0; i < 4; i++) {
      await page.keyboard.press('Tab');
      trapped &&= await page.evaluate(() => !!document.activeElement?.closest('#command-palette') || document.activeElement === document.body);
    }
    check('the focus stays in the palette', trapped);
    await page.keyboard.press('Escape');
    await dialog.waitFor({ state: 'hidden', timeout: 10000 });
    check('Escape closes the palette and gives the focus back', await trigger.evaluate(el => el === document.activeElement));
    await page.evaluate(() => { window.inAppNavigation = true; });
    await page.keyboard.press('Meta+k'); // Cmd+K on Apple devices
    await dialog.waitFor({ timeout: 10000 });
    check('Cmd+K opens the palette too', await input.evaluate(el => el === document.activeElement));
    await input.fill('pdf'); // Images to PDF, CSV to PDF, Markdown to PDF, Merge PDFs, Inspect PDF, Protect PDF, Fill PDF forms, then Gallery
    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('ArrowDown');
    const selected = await page.locator('#palette-results [aria-selected="true"]').innerText();
    const active = await input.getAttribute('aria-activedescendant');
    check('the arrow keys move the selection', /Gallery/.test(selected) && active === 'palette-option-gallery', `${active}: ${selected.split('\n')[0]}`);
    await page.keyboard.press('Enter');
    await page.waitForURL(/\/gallery$/, { timeout: 10000 });
    check('Enter opens the selected tool in the app', await page.evaluate(() => window.inAppNavigation === true) && !(await dialog.isVisible()), page.url());
  });

  // Invoice via deep link (served by invoice.html, like GitHub Pages)
  await step('invoice deep link + generate + download', async () => {
    const t0 = Date.now();
    await page.goto(`${base}/MoretusPDF/invoice`);
    await page.getByRole('button', { name: /load sample/i }).first().waitFor({ timeout: 60000 });
    check('invoice deep link reload boots the app', true, `${Date.now() - t0} ms to interactive`);
    // The first preview is automatic: it must appear before any click.
    await page.waitForFunction(() => /\d+ ms/.test(document.querySelector('[data-testid="generation-stats"]')?.innerText ?? ''), null, { timeout: 60000 });
    const auto = (await page.locator('[data-testid="generation-stats"]').first().innerText()).replace(/\s+/g, ' ').trim();
    check('invoice previews on load without a click', /\d+ ms/.test(auto), auto);
    await page.getByRole('button', { name: /load sample/i }).first().click();
    // Loading the sample over a draft asks for confirmation first.
    const confirm = page.getByRole('button', { name: /load the sample/i });
    if (await confirm.isVisible().catch(() => false)) await confirm.click();
    await page.getByText(/same input/i).first().waitFor({ timeout: 30000 });
    await page.waitForTimeout(1500);
    const stats = (await page.locator('[data-testid="generation-stats"]').first().innerText()).replace(/\s+/g, ' ').trim();
    check('invoice generates (stats shown, timed in the published app)', /\d+ ms/.test(stats), stats);
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(300); await page.screenshot({ path: path.join(shots, 'invoice.png'), fullPage: true });
    const [download] = await Promise.all([
      page.waitForEvent('download', { timeout: 30000, predicate: d => /^invoice-/.test(d.suggestedFilename()) }),
      page.getByRole('button', { name: /download pdf/i }).first().click(),
    ]);
    const file = path.join(shots, '..', download.suggestedFilename());
    await download.saveAs(file);
    const head = fs.readFileSync(file).subarray(0, 5).toString();
    check('invoice download is a PDF', head === '%PDF-', `${download.suggestedFilename()} ${fs.statSync(file).size} bytes`);

    // Factur-X, after the screenshot: the archival switch turns into PDF/A-3b, locked on, and the sample is a complete
    // e-invoice, so the preview regenerates and downloads as PDF/A-3 with its XML attached. Turned off again at the
    // end, since later steps reopen the saved draft: the same input then gives the same PDF as before.
    const hash = () => page.locator('[data-testid="generation-stats"] code').first().getAttribute('title');
    const plainHash = await hash();
    const facturx = page.locator('input[name="facturx"]');
    const archival = page.locator('input[name="archival"]');
    await facturx.check();
    const regenerated = await page.waitForFunction(prev => document.querySelector('[data-testid="generation-stats"] code')?.title !== prev, plainHash, { timeout: 60000 }).then(() => true, () => false);
    const archivalLabel = (await page.locator('label', { has: archival }).innerText()).trim();
    check('Factur-X shows the archival switch as PDF/A-3b, on and disabled', /PDF\/A-3b/.test(archivalLabel) && await archival.isChecked() && await archival.isDisabled(), archivalLabel);
    const problems = await page.getByText('Not a valid Factur-X invoice yet').count();
    const generationError = await page.getByText(/could not be generated|cannot be a Factur-X PDF/i).count();
    check('Factur-X invoice generates from the sample (no problem listed)', regenerated && problems === 0 && generationError === 0,
      `regenerated: ${regenerated}, problems: ${problems}, errors: ${generationError}, ${(await hash() ?? '').slice(0, 8)}`);
    const [facturxDownload] = await Promise.all([
      page.waitForEvent('download', { timeout: 30000, predicate: d => /^invoice-/.test(d.suggestedFilename()) }),
      page.getByRole('button', { name: /download pdf/i }).first().click(),
    ]);
    const facturxFile = path.join(shots, '..', `facturx-${facturxDownload.suggestedFilename()}`); // not invoice-*: a later step picks that one
    await facturxDownload.saveAs(facturxFile);
    const facturxPdf = fs.readFileSync(facturxFile).toString('latin1');
    check('Factur-X download is a PDF/A-3 with an alternative attachment', facturxPdf.startsWith('%PDF-') && facturxPdf.includes('pdfaid:part>3<') && /\/AFRelationship\s*\/Alternative/.test(facturxPdf),
      `${facturxDownload.suggestedFilename()} ${fs.statSync(facturxFile).size} bytes`);
    // An incomplete e-invoice still previews, but lists its problems and holds the download back until fixed.
    const hashIs = (want, same) => page.waitForFunction(([prev, eq]) => (document.querySelector('[data-testid="generation-stats"] code')?.title === prev) === eq, [want, same], { timeout: 60000 }).then(() => true, () => false);
    const facturxHash = await hash();
    const issuerCountry = page.locator('input[autocomplete="country"]').first();
    const downloadButton = page.getByRole('button', { name: /download pdf/i }).first();
    const problemsAlert = page.getByText('Not a valid Factur-X invoice yet').first();
    await issuerCountry.fill('');
    await issuerCountry.press('Tab');
    const flagged = await problemsAlert.waitFor({ state: 'visible', timeout: 30000 }).then(() => true, () => false);
    const withoutCountry = await hashIs(facturxHash, false);
    check('Factur-X without your country lists the problem and disables the download', flagged && withoutCountry && await downloadButton.isDisabled(),
      `alert: ${flagged}, regenerated: ${withoutCountry}, download disabled: ${await downloadButton.isDisabled()}`);
    await issuerCountry.fill('BE');
    await issuerCountry.press('Tab');
    const fixed = await problemsAlert.waitFor({ state: 'hidden', timeout: 30000 }).then(() => true, () => false);
    const facturxBack = await hashIs(facturxHash, true);
    check('putting the country back clears the problem and enables the download again', fixed && facturxBack && await downloadButton.isEnabled(),
      `alert gone: ${fixed}, same Factur-X PDF: ${facturxBack}, ${(await hash() ?? '').slice(0, 8)}`);
    await facturx.uncheck();
    const back = await hashIs(plainHash, true);
    check('turning Factur-X off gives back the plain invoice, byte for byte', back && !(await archival.isDisabled()), (await hash() ?? '').slice(0, 8));
    // The archival switch (bound by hand through SetArchival) regenerates as PDF/A-2b, and off again gives the plain PDF back.
    await archival.check();
    const archived = await hashIs(plainHash, false);
    await archival.uncheck();
    const plainAgain = await hashIs(plainHash, true);
    check('the archival switch regenerates the invoice, and off again gives the plain PDF back', archived && plainAgain && !(await archival.isChecked()),
      `archival regenerated: ${archived}, plain again: ${plainAgain}, ${(await hash() ?? '').slice(0, 8)}`);
  });

  // Gallery: the overview, a sample deep link, then every sample in turn through the sample list
  await step('gallery', async () => {
    await page.goto(`${base}/MoretusPDF/gallery`);
    await booted();
    await settle();
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(300); await page.screenshot({ path: path.join(shots, 'gallery.png'), fullPage: true });
    await page.goto(`${base}/MoretusPDF/gallery/svg-vectors`);
    await page.getByText(/same input/i).first().waitFor({ timeout: 60000 });
    await page.waitForTimeout(1500);
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(300); await page.screenshot({ path: path.join(shots, 'gallery-sample.png'), fullPage: true });
    check('gallery sample previews', (await page.locator('iframe').count()) > 0);
    await page.getByRole('tab', { name: 'C# source' }).click();
    await checkHighlighted('gallery C# source', page.locator('pre[aria-label^="C# source of"]'), page.getByRole('button', { name: "Copy the sample's C# source" }));
    await page.getByRole('tab', { name: 'Preview' }).click();

    const samples = page.locator('nav[aria-label="Samples"] a');
    const count = await samples.count();
    const generated = [];
    const tabTitles = []; // [sample, document.title]: SiteHead's Title parameter names the sample in the tab
    let previous = await page.locator('[data-testid="generation-stats"] code').first().getAttribute('title');
    for (let i = 0; i < count; i++) {
      const link = samples.nth(i);
      const title = (await link.locator('span').first().innerText()).trim();
      await link.click();
      await page.locator('#sample-heading', { hasText: title }).waitFor({ timeout: 30000 });
      tabTitles.push([title, await page.title()]);
      // Done when the stats show another hash than the previous sample's (or the page reports a failure).
      await page.waitForFunction(prev => {
        const code = document.querySelector('#sample-detail [data-testid="generation-stats"] code');
        return /could not be generated/i.test(document.querySelector('#sample-detail').innerText) || (code && code.title !== prev);
      }, previous, { timeout: 60000 });
      const hash = await page.locator('#sample-detail [data-testid="generation-stats"] code').first().getAttribute('title').catch(() => null);
      const failed = await page.locator('#sample-detail').getByText(/could not be generated/i).count();
      if (!failed && hash && (await page.locator('#sample-detail iframe').count()) > 0) generated.push(`${title} ${hash.slice(0, 8)}`);
      previous = hash;
    }
    const unique = new Set(generated.map(g => g.split(' ').pop())).size;
    check(`every gallery sample generates a preview (${generated.length}/${count})`, count === 6 && generated.length === count && unique === count, generated.join(', '));
    const wrongTitles = tabTitles.filter(([sample, tab]) => !tab.startsWith(`${sample} · `));
    check('each gallery sample names itself in the tab title', tabTitles.length === count && wrongTitles.length === 0, (wrongTitles.length ? wrongTitles : tabTitles.slice(0, 2)).map(t => t.join(' => ')).join(' | '));
  });

  // Mobile layout
  await step('mobile', async () => {
    await page.setViewportSize({ width: 390, height: 844 });
    // Home: the hero's code sample is wider than a phone; it must scroll inside its block, not widen the page.
    await page.goto(`${base}/MoretusPDF/`);
    await booted();
    await page.waitForTimeout(600);
    const homeOverflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
    check('no horizontal overflow on mobile (home)', homeOverflow <= 0, homeOverflow > 0 ? `${homeOverflow}px too wide` : '');
    await page.getByRole('button', { name: 'Open menu' }).click();
    const mobileTools = await page.locator('#mobile-nav a[href]').evaluateAll(as => as.map(a => a.getAttribute('href')));
    check('the mobile menu lists every tool', routes.filter(r => r !== '').every(t => mobileTools.includes(t)), mobileTools.join(' '));
    await page.screenshot({ path: path.join(shots, 'home-mobile-menu.png') });
    await page.getByRole('button', { name: 'Close menu' }).click();
    await page.goto(`${base}/MoretusPDF/invoice`);
    await page.getByRole('button', { name: /load sample/i }).first().waitFor({ timeout: 60000 });
    await page.waitForTimeout(1500);
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(300); await page.screenshot({ path: path.join(shots, 'invoice-mobile.png'), fullPage: false });
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth);
    check('no horizontal overflow on mobile (invoice)', !overflow);
    await page.setViewportSize({ width: 1440, height: 1000 });
  });

  // The extra font fails to download: Typography says so, and picking it again once the network is back generates
  // it. A context of its own, so the expected errors stay out of the checks above and below.
  await step('extra font failure and retry', async () => {
    // No service worker: page.route() does not see the requests a worker makes.
    const failing = await browser.newContext({ viewport: { width: 1440, height: 1000 }, serviceWorkers: 'block' });
    try {
      const p = await failing.newPage();
      await p.route('**/fonts/Roboto-Light.ttf', route => route.abort());
      await p.goto(`${base}/MoretusPDF/gallery/typography`);
      await p.locator('#sample-detail').getByText(/could not be downloaded/i).waitFor({ timeout: 60000 });
      check('typography reports a failed extra font', (await p.locator('#sample-detail iframe').count()) === 0);
      await p.unroute('**/fonts/Roboto-Light.ttf');
      // No retry button: picking another sample, then Typography again, downloads the extra font again.
      await p.locator('nav[aria-label="Samples"] a[href$="gallery/svg-vectors"]').click();
      await p.locator('#sample-detail [data-testid="generation-stats"] code').waitFor({ timeout: 60000 });
      await p.locator('nav[aria-label="Samples"] a[href$="gallery/typography"]').click();
      await p.locator('#sample-heading', { hasText: 'Typography' }).waitFor({ timeout: 30000 });
      await p.waitForFunction(() => {
        const detail = document.querySelector('#sample-detail');
        const code = detail?.querySelector('[data-testid="generation-stats"] code');
        return /could not be/i.test(detail?.innerText ?? '') || (code && detail.querySelector('iframe'));
      }, null, { timeout: 60000 });
      const failed = await p.locator('#sample-detail').getByText(/could not be/i).count();
      const stats = (await p.locator('#sample-detail [data-testid="generation-stats"]').first().innerText().catch(() => '')).replace(/\s+/g, ' ').trim();
      check('typography generates once the extra font downloads', !failed && /\d+ ms/.test(stats), stats);
    } finally {
      await failing.close();
    }
  });

  // Home, invoice and gallery never need PdfPig: it must not have been downloaded so far.
  check('PdfPig and CodePages are not fetched before /merge', lazy.length === 0, lazy.join(', '));
  check('Markdig is not fetched before /markdown-to-pdf', markdig.length === 0, markdig.join(', '));

  // Merge, reached through the navbar's Tools menu (in-app navigation): the router fetches PdfPig first.
  await step('merge', async () => {
    await page.goto(`${base}/MoretusPDF/`);
    await booted();
    await page.locator('header').getByRole('button', { name: 'Tools', exact: true }).click();
    await page.locator('#tools-menu a[href="merge"]').click();
    await page.getByRole('button', { name: /sample files/i }).first().waitFor({ timeout: 60000 });
    const menuOpen = await page.locator('#tools-menu').evaluate(el => el.matches(':popover-open'));
    const toolsActive = await page.locator('header').getByRole('button', { name: 'Tools', exact: true }).evaluate(el => el.classList.contains('menu-active'));
    check('the Tools menu closes after opening a tool, and marks it current', !menuOpen && toolsActive, `open: ${menuOpen}, active: ${toolsActive}`);
    await page.getByRole('button', { name: /sample files/i }).first().click();
    await page.getByRole('button', { name: /^merge/i }).first().click();
    await page.getByText(/scan-damaged\.pdf/i).last().waitFor({ timeout: 30000 });
    await page.getByText(/same input/i).first().waitFor({ timeout: 30000 });
    await page.waitForTimeout(1500);
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(300); await page.screenshot({ path: path.join(shots, 'merge.png'), fullPage: true });
    const skipped = await page.getByText(/skipped/i).count();
    check('merge works and reports the damaged file as skipped', skipped > 0);
    const [download] = await Promise.all([
      page.waitForEvent('download', { timeout: 30000, predicate: d => /^merged/.test(d.suggestedFilename()) }),
      page.getByRole('button', { name: /download/i }).first().click(),
    ]);
    const file = path.join(shots, '..', download.suggestedFilename());
    await download.saveAs(file);
    mergedFile = file;
    check('merge download is a PDF', fs.readFileSync(file).subarray(0, 5).toString() === '%PDF-', download.suggestedFilename());
  });

  check('PdfPig and CodePages are fetched for /merge', lazy.some(f => /^UglyToad\.PdfPig\./.test(f)) && lazy.some(f => /^System\.Text\.Encoding\.CodePages/.test(f)), [...new Set(lazy)].join(', '));

  // Merge through a deep link (a reload served by merge.html): the router loads PdfPig on the first navigation too.
  await step('merge deep link reload', async () => {
    await page.goto(`${base}/MoretusPDF/merge`);
    await page.getByRole('button', { name: /sample files/i }).first().waitFor({ timeout: 60000 });
    await page.getByRole('button', { name: /sample files/i }).first().click();
    await page.getByRole('button', { name: /^merge/i }).first().click();
    await page.getByText(/same input/i).first().waitFor({ timeout: 30000 });
    check('merge deep link reload boots the app and merges', (await page.getByText(/skipped/i).count()) > 0);
  });

  // Inspect: what a PDF contains, its text, and the repair of a damaged file, all in the browser.
  await step('inspect', async () => {
    await page.goto(`${base}/MoretusPDF/inspect`);
    await page.getByRole('button', { name: /^try with a sample$/i }).waitFor({ timeout: 60000 });
    await page.getByRole('button', { name: /^try with a sample$/i }).click();
    await page.locator('#inspect-report').waitFor({ timeout: 30000 });
    const report = await page.locator('#inspect-report').innerText();
    check('inspect reports pages, fonts and bookmarks of the sample', /Pages\s*2/.test(report) && /Roboto/.test(report) && /Appendix/.test(report) && /Quarterly report/.test(report), report.replace(/\s+/g, ' ').slice(0, 200));
    await page.getByRole('button', { name: /extract the text/i }).click();
    await page.locator('#inspect-text').waitFor({ timeout: 30000 });
    check('inspect extracts the text per page', /Revenue grew/.test(await page.locator('#inspect-text').innerText()));
    await page.getByRole('button', { name: /copy the text of every page/i }).click();
    await page.waitForTimeout(300);
    check('inspect copies the text', /Revenue grew/.test(await page.evaluate(() => navigator.clipboard.readText())));
    const [txt] = await Promise.all([
      page.waitForEvent('download', { timeout: 30000, predicate: d => /\.txt$/.test(d.suggestedFilename()) }),
      page.getByRole('button', { name: /download \.txt/i }).click(),
    ]);
    const txtFile = path.join(shots, '..', txt.suggestedFilename());
    await txt.saveAs(txtFile);
    check('inspect downloads the text as UTF-8', /Revenue grew/.test(fs.readFileSync(txtFile, 'utf8')), txt.suggestedFilename());
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(300);
    await page.screenshot({ path: path.join(shots, 'inspect.png'), fullPage: true });

    await page.getByRole('button', { name: /damaged sample/i }).click();
    check('inspect says why a damaged file cannot be read', /not a readable PDF/.test(await page.locator('#inspect-error').innerText()));
    await page.getByRole('button', { name: /repair this file/i }).click();
    await page.locator('#repair-result').getByText(/^Fixed:/).waitFor({ timeout: 30000 });
    await page.locator('#repair').scrollIntoViewIfNeeded();
    await page.screenshot({ path: path.join(shots, 'inspect-repair.png'), fullPage: true });
    const [fixed] = await Promise.all([
      page.waitForEvent('download', { timeout: 30000, predicate: d => /-repaired\.pdf$/.test(d.suggestedFilename()) }),
      page.getByRole('button', { name: /download .*-repaired\.pdf/i }).click(),
    ]);
    const fixedFile = path.join(shots, '..', fixed.suggestedFilename());
    await fixed.saveAs(fixedFile);
    check('inspect repairs the damaged sample into a PDF', fs.readFileSync(fixedFile).subarray(0, 5).toString() === '%PDF-', fixed.suggestedFilename());

    await page.setViewportSize({ width: 390, height: 844 });
    await page.getByRole('button', { name: /^try with a sample$/i }).click();
    await page.locator('#inspect-report').waitFor({ timeout: 30000 });
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
    check('no horizontal overflow on mobile (inspect)', overflow <= 0, overflow > 0 ? `${overflow}px too wide` : '');
    await page.screenshot({ path: path.join(shots, 'inspect-mobile.png'), fullPage: true });
  });

  // Metadata: read the Info fields of a sample, edit two of them, strip everything, all in the browser.
  await step('metadata', async () => {
    await page.setViewportSize({ width: 1440, height: 1000 });
    await page.goto(`${base}/MoretusPDF/metadata`);
    await page.getByRole('button', { name: /^try with a sample$/i }).waitFor({ timeout: 60000 });
    await page.getByRole('button', { name: /^try with a sample$/i }).click();
    await page.locator('#metadata-form').waitFor({ timeout: 30000 });
    check('metadata shows the sample\'s fields', (await page.locator('#metadata-title').inputValue()) === 'Quarterly report' && (await page.locator('#metadata-author').inputValue()) === 'Studio Vrijdagmarkt');
    await page.locator('#metadata-title').fill('Rapport trimestriel – café');
    await page.locator('#metadata-subject').fill('');
    await page.locator('#metadata-save').click();
    await page.locator('#metadata-summary').waitFor({ timeout: 30000 });
    const code = await page.locator('code', { hasText: 'PdfMerger.Merge' }).first().innerText();
    check('metadata shows the C# of the change', /Title = "Rapport trimestriel – café"/.test(code) && /Subject = ""/.test(code), code.slice(0, 200));
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(500);
    await page.screenshot({ path: path.join(shots, 'metadata.png'), fullPage: true });
    const [edited] = await Promise.all([
      page.waitForEvent('download', { timeout: 30000, predicate: d => /-metadata\.pdf$/.test(d.suggestedFilename()) }),
      page.getByRole('button', { name: /download .*-metadata\.pdf/i }).click(),
    ]);
    const editedFile = path.join(shots, '..', edited.suggestedFilename());
    await edited.saveAs(editedFile);
    const editedText = fs.readFileSync(editedFile).toString('latin1');
    check('metadata downloads a PDF with the new title and without the cleared subject', editedText.startsWith('%PDF-') && /\/Title/.test(editedText) && !/\/Subject/.test(editedText), edited.suggestedFilename());
    await page.locator('#metadata-strip').click();
    await page.getByText(/no Info dictionary and no XMP/i).waitFor({ timeout: 30000 });
    const [stripped] = await Promise.all([
      page.waitForEvent('download', { timeout: 30000, predicate: d => /-metadata\.pdf$/.test(d.suggestedFilename()) }),
      page.getByRole('button', { name: /download .*-metadata\.pdf/i }).click(),
    ]);
    const strippedFile = path.join(shots, '..', 'stripped-' + stripped.suggestedFilename());
    await stripped.saveAs(strippedFile);
    const strippedText = fs.readFileSync(strippedFile).toString('latin1');
    check('metadata strip leaves no Info field', strippedText.startsWith('%PDF-') && !/\/(Author|Subject|Keywords|Creator|Producer|CreationDate|ModDate)/.test(strippedText) && !/xmpmeta/.test(strippedText));
    await page.setViewportSize({ width: 390, height: 844 });
    await page.getByRole('button', { name: /^try with a sample$/i }).click();
    await page.locator('#metadata-form').waitFor({ timeout: 30000 });
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
    check('no horizontal overflow on mobile (metadata)', overflow <= 0, overflow > 0 ? `${overflow}px too wide` : '');
    await page.screenshot({ path: path.join(shots, 'metadata-mobile.png'), fullPage: true });
  });

  // Protect: AES-256 encryption of a sample with an open password, in the browser (the managed AES path on WebAssembly).
  // The code panel shows the settings but reads the passwords from the environment: the typed one never appears.
  await step('protect', async () => {
    await page.setViewportSize({ width: 1440, height: 1000 });
    await page.goto(`${base}/MoretusPDF/protect`);
    await page.getByRole('button', { name: /^try with a sample$/i }).waitFor({ timeout: 60000 });
    await page.getByRole('button', { name: /^try with a sample$/i }).click();
    await page.locator('#protect-form').waitFor({ timeout: 30000 });
    const password = 'verify-sesame';
    await page.locator('#protect-password').fill(password);
    await page.locator('#protect-confirm').fill(password);
    await page.locator('#protect-allow-printing').uncheck();
    await page.locator('#protect-allow-comments').uncheck();
    await page.locator('#protect-allow-editing').uncheck();
    await page.locator('#protect-run').click();
    await page.locator('#protect-summary').waitFor({ timeout: 60000 });
    const summary = await page.locator('#protect-summary').innerText();
    check('protect says the file is encrypted and what it does not allow', /AES-256/.test(summary) && /opens with the password/.test(summary)
      && /printing, comments and editing not allowed/.test(summary), summary);
    check('protect warns that without an owner password the open password lifts the restrictions', /also lifts the restrictions/.test(summary), summary);
    const code = await page.locator('code', { hasText: 'Encryption256Bit' }).first().innerText();
    check('protect shows the C# with the passwords from the environment', code.includes('Encrypt(new DocumentOperation.Encryption256Bit')
      && code.includes('PDF_USER_PASSWORD') && /AllowPrinting = false/.test(code) && /AllowAnnotation = false/.test(code)
      && /AllowModification = false/.test(code) && !/AllowFillingForms = false/.test(code) && !code.includes(password), code.slice(0, 300));
    check('protect offers no "Continue with" (the other tools cannot decrypt AES in the browser)', (await page.locator('summary', { hasText: 'Continue with' }).count()) === 0);
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(500);
    await page.screenshot({ path: path.join(shots, 'protect.png'), fullPage: true });
    const [download] = await Promise.all([
      page.waitForEvent('download', { timeout: 30000, predicate: d => /-protected\.pdf$/.test(d.suggestedFilename()) }),
      page.getByRole('button', { name: /download .*-protected\.pdf/i }).click(),
    ]);
    const file = path.join(shots, '..', download.suggestedFilename());
    await download.saveAs(file);
    const text = fs.readFileSync(file).toString('latin1');
    check('protect downloads an AES-256 (R 6) encrypted PDF', text.startsWith('%PDF-') && /\/Encrypt\s/.test(text) && /\/R\s+6\b/.test(text) && /\/AESV3/.test(text) && !/Quarterly report/.test(text), download.suggestedFilename());
    await page.locator('#protect-confirm').fill('something else');
    await page.locator('#protect-run').click();
    await page.locator('#protect-error').waitFor({ timeout: 10000 });
    check('protect refuses a confirmation that differs', /not the same/.test(await page.locator('#protect-error').innerText()));
    check('protect drops the earlier result once a setting changes', (await page.locator('#protect-summary').count()) === 0
      && (await page.getByRole('button', { name: /download .*-protected\.pdf/i }).count()) === 0);
    await page.locator('#protect-password').fill('p\u00e4ssw\u00f6rd');
    await page.locator('#protect-confirm').fill('p\u00e4ssw\u00f6rd');
    await page.locator('#protect-run').click();
    await page.locator('#protect-error').filter({ hasText: /non-ASCII password/ }).waitFor({ timeout: 10000 });
    check('protect explains that a non-ASCII password needs normalisation data', /non-ASCII password/.test(await page.locator('#protect-error').innerText()));
    await page.setViewportSize({ width: 390, height: 844 });
    await page.waitForTimeout(300);
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
    check('no horizontal overflow on mobile (protect)', overflow <= 0, overflow > 0 ? `${overflow}px too wide` : '');
    await page.screenshot({ path: path.join(shots, 'protect-mobile.png'), fullPage: true });
  });

  // Forms: the sample registration form, a typed value with characters outside Latin-1, flattened, then the download.
  await step('forms', async () => {
    await page.setViewportSize({ width: 1440, height: 1000 });
    await page.goto(`${base}/MoretusPDF/forms`);
    await page.locator('#forms-sample:not([disabled])').waitFor({ timeout: 60000 });
    await page.locator('#forms-sample').click();
    await page.locator('#forms-form').waitFor({ timeout: 30000 });
    check('forms lists the eight fields of the sample', /^8 fields$/.test((await page.locator('#forms-count').innerText()).trim()));
    check('forms disables the read-only reference field', await page.locator('[data-field="reference"] input').isDisabled());
    await page.locator('[data-field="attendee.name"] input').fill('Zo\u00eb \u0141\u00f3d\u017a');
    await page.locator('[data-field="ticket"] input[value="vip"]').check();
    await page.locator('[data-field="consent"] input').check();
    await page.locator('#forms-flatten').check();
    await page.locator('#forms-run').click();
    await page.locator('#forms-summary').waitFor({ timeout: 60000 });
    check('forms flattens the filled form', /^Flattened: 3 values changed/.test(await page.locator('#forms-summary').innerText()));
    const shown = await page.locator('pre code, code').allInnerTexts();
    check('forms shows the C# with the typed values', shown.some(text => text.includes('PdfForm.Fill(pdf') && text.includes('["ticket"] = "vip"') && text.includes('Flatten = true')), shown.join(' ').slice(0, 200));
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(500);
    await page.screenshot({ path: path.join(shots, 'forms.png'), fullPage: true });
    const [download] = await Promise.all([
      page.waitForEvent('download', { timeout: 30000, predicate: d => /-flattened\.pdf$/.test(d.suggestedFilename()) }),
      page.getByRole('button', { name: /download .*-flattened\.pdf/i }).click(),
    ]);
    const file = path.join(shots, '..', download.suggestedFilename());
    await download.saveAs(file);
    const text = fs.readFileSync(file).toString('latin1');
    check('forms downloads the original file followed by an incremental update', text.startsWith('%PDF-') && (text.match(/startxref/g) || []).length === 2 && /\/Prev\s+\d+/.test(text), download.suggestedFilename());
    await page.locator('[data-field="attendee.country"] select').selectOption('France');
    check('forms drops the earlier result once a value changes', (await page.locator('#forms-summary').count()) === 0);
    await page.setViewportSize({ width: 390, height: 844 });
    await page.waitForTimeout(300);
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
    check('no horizontal overflow on mobile (forms)', overflow <= 0, overflow > 0 ? `${overflow}px too wide` : '');
    await page.screenshot({ path: path.join(shots, 'forms-mobile.png'), fullPage: true });
  });

  // Digital signatures: the bundled sample, a real PdfSigner signature with a throwaway self-signed certificate. The
  // page checks it here (the digest in C#, the signature value with Web Crypto); it cannot sign in the browser.
  await step('sign', async () => {
    await page.setViewportSize({ width: 1440, height: 1000 });
    await page.goto(`${base}/MoretusPDF/sign`);
    await page.locator('#sign-sample:not([disabled])').waitFor({ timeout: 60000 });
    check('sign warns that the chain and revocation are not checked', /chain and revocation are not checked/.test(await page.locator('#sign-trust').innerText()));
    check('sign explains that the browser cannot sign', /X509Certificate2/.test(await page.locator('#sign-browser-note').innerText()));
    const shown = await page.locator('pre code, code').allInnerTexts();
    check('sign shows the C# that signs on a server', shown.some(text => text.includes('SignatureField("approval")') && text.includes('PdfSigner.Sign(pdf')), shown.join(' ').slice(0, 200));
    await page.locator('#sign-sample').click();
    const card = page.locator('#sign-card-0');
    await card.waitFor({ timeout: 60000 });
    await page.waitForFunction(() => !['pending', null, undefined].includes(document.querySelector('#sign-card-0')?.getAttribute('data-webcrypto')), null, { timeout: 30000 });
    check('sign: the sample\'s document digest is valid', (await card.getAttribute('data-digest')) === 'valid', await page.locator('#sign-digest-0').innerText());
    check('sign: Web Crypto verifies the sample\'s signature value', (await card.getAttribute('data-webcrypto')) === 'valid', await page.locator('#sign-webcrypto-0').innerText());
    const text = (await card.innerText()).replace(/\s+/g, ' ');
    check('sign: the card shows the field, the signer, the whole-file range and the verdict', /Field approval/.test(text) && /MoretusPDF Studio demo, self-signed/.test(text)
      && /The whole file/.test(text) && /Approved for payment/.test(text) && /Valid signature/.test(text), text.slice(0, 240));
    check('sign labels the sample as self-signed', /self-signed/.test(await page.locator('#sign-sample-note').innerText()));
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(500);
    await page.screenshot({ path: path.join(shots, 'signatures.png'), fullPage: true });
    await page.setViewportSize({ width: 390, height: 844 });
    await page.waitForTimeout(300);
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
    check('no horizontal overflow on mobile (sign)', overflow <= 0, overflow > 0 ? `${overflow}px too wide` : '');
    await page.screenshot({ path: path.join(shots, 'signatures-mobile.png'), fullPage: true });
    await page.setViewportSize({ width: 1440, height: 1000 });
    // The watermark page's "not a digital signature" note links here.
    await page.goto(`${base}/MoretusPDF/watermark`);
    const link = page.locator('#stamp-sign-link');
    await link.waitFor({ timeout: 60000 });
    check('the watermark notice links to the signatures page', /(?:^|\/)sign$/.test(await link.getAttribute('href') ?? ''), await link.getAttribute('href'));
  });

  // Images to PDF: a deep link, the samples (two PNGs, an SVG and a damaged file), then the PDF, the code and a phone.
  await step('images to pdf', async () => {
    const lazyBefore = lazy.length;
    await page.goto(`${base}/MoretusPDF/images-to-pdf`);
    await page.getByRole('button', { name: /sample files/i }).first().waitFor({ timeout: 60000 });
    await page.getByRole('button', { name: /sample files/i }).first().click();
    const rows = page.locator('section[aria-labelledby="images-heading"] ol > li');
    await rows.nth(3).waitFor({ timeout: 10000 });
    check('images to pdf lists the four sample files and flags the damaged one', (await rows.count()) === 4 && /scan-damaged\.png[\s\S]*left out/.test(await rows.nth(3).innerText()));
    await page.getByRole('button', { name: /^create pdf/i }).click();
    await page.getByText(/3 pages, one per image/i).waitFor({ timeout: 30000 });
    await page.getByText(/1 file was left out/i).waitFor({ timeout: 10000 });
    check('images to pdf names the damaged file and converts the others', (await page.locator('.alert-warning', { hasText: 'scan-damaged.png' }).count()) > 0);
    await page.getByText(/Created in/i).first().waitFor({ timeout: 10000 });
    const code = await page.locator('section[aria-labelledby="code-heading"] code').innerText();
    check('images to pdf shows the C# of the current settings', (code.match(/container\.Page\(/g) || []).length === 3 && /Svg\(File\.ReadAllText\("badge\.svg"\)\)/.test(code));
    await page.getByLabel('Page size').selectOption({ label: 'Letter' });
    await page.waitForFunction(() => /PageSizes\.Letter/.test(document.querySelector('section[aria-labelledby="code-heading"] code').textContent));
    check('images to pdf: changing a setting marks the result stale', await page.getByText(/create again/i).first().isVisible());
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(500);
    await page.screenshot({ path: path.join(shots, 'images-to-pdf.png'), fullPage: true });
    const [download] = await Promise.all([
      page.waitForEvent('download', { timeout: 30000, predicate: d => /^images/.test(d.suggestedFilename()) }),
      page.getByRole('button', { name: /download/i }).first().click(),
    ]);
    const file = path.join(shots, '..', download.suggestedFilename());
    await download.saveAs(file);
    check('images to pdf download is a PDF', fs.readFileSync(file).subarray(0, 5).toString() === '%PDF-', download.suggestedFilename());
    check('images to pdf does not load PdfPig', lazy.length === lazyBefore, lazy.slice(lazyBefore).join(', '));
    await page.setViewportSize({ width: 390, height: 844 });
    await page.waitForTimeout(500);
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
    check('no horizontal overflow on mobile (images to pdf)', overflow <= 0, overflow > 0 ? `${overflow}px too wide` : '');
    await page.screenshot({ path: path.join(shots, 'images-to-pdf-mobile.png'), fullPage: true });
    await page.setViewportSize({ width: 1440, height: 1000 });
  });

  // CSV to PDF: a deep link, the sample (semicolons, a decimal comma, quoted fields), then a table that breaks across
  // pages with its header repeated, the code, the download and a phone. Nothing is uploaded, and PdfPig is not loaded.
  await step('csv to pdf', async () => {
    const lazyBefore = lazy.length;
    await page.goto(`${base}/MoretusPDF/csv-to-pdf`);
    await page.getByRole('button', { name: /try with a sample/i }).first().waitFor({ timeout: 60000 });
    await page.getByRole('button', { name: /try with a sample/i }).first().click();
    await page.locator('[data-testid="csv-summary"]').waitFor({ timeout: 10000 });
    const summary = await page.locator('[data-testid="csv-summary"]').innerText();
    check('csv to pdf detects the semicolon delimiter, 7 columns and 120 rows', /semicolon/.test(summary) && /7 columns/.test(summary) && /120 rows/.test(summary), summary);
    check('csv to pdf names the right-aligned numeric columns', /Right-aligned as numbers: Quantity, Unit price, Total/.test(await page.locator('#data-status').innerText()));
    await page.getByRole('button', { name: /^create pdf/i }).click();
    await page.getByText(/\d+ pages, 120 rows/).first().waitFor({ timeout: 30000 });
    check('csv to pdf makes a table of several pages', Number((await page.getByText(/\d+ pages, 120 rows/).first().innerText()).match(/(\d+) pages/)[1]) > 1);
    await page.getByText(/Created in/i).first().waitFor({ timeout: 10000 });
    const code = await page.locator('section[aria-labelledby="code-heading"] code').innerText();
    check('csv to pdf shows the C# of the current settings', /grid\.Header/.test(code) && /\/\/ \.\.\. 115 more rows/.test(code) && /Sales, January/.test(code));
    await page.getByLabel('Delimiter').selectOption({ label: 'Comma' });
    await page.waitForFunction(() => /comma/.test(document.querySelector('[data-testid="csv-summary"]')?.textContent ?? '') || document.querySelector('#data-status')?.textContent.includes('This data'));
    check('csv to pdf: changing the delimiter marks the result stale', await page.getByText(/create again/i).first().isVisible());
    await page.getByLabel('Delimiter').selectOption({ label: 'Auto-detect' });
    await page.locator('[data-testid="csv-summary"]').getByText(/Detected semicolon/).waitFor({ timeout: 10000 });
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(500);
    await page.screenshot({ path: path.join(shots, 'csv-to-pdf.png'), fullPage: true });
    const [download] = await Promise.all([
      page.waitForEvent('download', { timeout: 30000, predicate: d => /^table/.test(d.suggestedFilename()) }),
      page.getByRole('button', { name: /download/i }).first().click(),
    ]);
    const file = path.join(shots, '..', download.suggestedFilename());
    await download.saveAs(file);
    check('csv to pdf download is a PDF', fs.readFileSync(file).subarray(0, 5).toString() === '%PDF-', download.suggestedFilename());
    check('csv to pdf does not load PdfPig', lazy.length === lazyBefore, lazy.slice(lazyBefore).join(', '));
    await page.setViewportSize({ width: 390, height: 844 });
    await page.waitForTimeout(500);
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
    check('no horizontal overflow on mobile (csv to pdf)', overflow <= 0, overflow > 0 ? `${overflow}px too wide` : '');
    await page.screenshot({ path: path.join(shots, 'csv-to-pdf-mobile.png'), fullPage: true });
    await page.setViewportSize({ width: 1440, height: 1000 });
  });

  // Labels and QR codes, through a deep link (labels.html): the sample is 25 customers on a 3 x 7 sheet with a QR code each
  // (21 on the first sheet, 4 on the second), a start position moves the first label, an unknown field is said, and nothing leaves the page.
  await step('labels', async () => {
    const lazyBefore = lazy.length;
    const externalBefore = external.length;
    await page.goto(`${base}/MoretusPDF/labels`);
    const status = page.locator('[data-testid="labels-status"]');
    await status.filter({ hasText: 'Up to date' }).waitFor({ timeout: 60000 });
    check('labels lays the 25-row sample out on 2 sheets', /25 labels on 2 sheets/.test(await page.locator('[data-testid="labels-count"]').innerText()), await page.locator('[data-testid="labels-count"]').innerText());
    check('labels does not load PdfPig', lazy.length === lazyBefore, lazy.slice(lazyBefore).join(', '));
    const code = await page.locator('section[aria-labelledby="code-heading"] pre code').innerText();
    check('labels shows the C# of the sheet, with the QR code as an Svg path', /ConstantItem\(63\.5f, Unit\.Millimetre\)/.test(code) && /\.Svg\(QrSvg\(/.test(code), code.slice(0, 80));
    await page.locator('#start').fill('20');
    await status.filter({ hasText: 'Up to date' }).waitFor({ timeout: 30000 });
    await page.waitForFunction(() => /on 3 sheets/.test(document.querySelector('[data-testid="labels-count"]')?.textContent ?? ''), null, { timeout: 30000 });
    check('labels: starting at slot 20 pushes the 25 labels onto 3 sheets (2 on the first)', /25 labels on 3 sheets/.test(await page.locator('[data-testid="labels-count"]').innerText()));
    await page.locator('#label-text').fill('{Name}\n{Phone}');
    await page.locator('[data-testid="labels-missing"]').waitFor({ timeout: 30000 });
    check('labels names a field that matches no column', /\{Phone\} is not a column/.test(await page.locator('[data-testid="labels-missing"]').innerText()), await page.locator('[data-testid="labels-missing"]').innerText());
    await page.locator('#label-text').fill('{Name}\n{Street}\n{Postcode} {City}');
    await page.locator('#start').fill('1');
    await page.getByLabel('Label sheet (A4)').selectOption({ label: '4 x 10, 48.5 x 25.4 mm (small)' });
    await page.waitForFunction(() => /25 labels on 1 sheet\b/.test(document.querySelector('[data-testid="labels-count"]')?.textContent ?? ''), null, { timeout: 30000 });
    check('labels: the 4 x 10 sheet holds the 25 labels on 1 sheet', /25 labels on 1 sheet/.test(await page.locator('[data-testid="labels-count"]').innerText()));
    await page.getByLabel('Label sheet (A4)').selectOption({ label: '3 x 7, 63.5 x 38.1 mm (address)' });
    await status.filter({ hasText: 'Up to date' }).waitFor({ timeout: 30000 });
    await page.waitForFunction(() => /25 labels on 2 sheets/.test(document.querySelector('[data-testid="labels-count"]')?.textContent ?? ''), null, { timeout: 30000 });
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(500);
    await page.screenshot({ path: path.join(shots, 'labels.png'), fullPage: true });
    const [download] = await Promise.all([
      page.waitForEvent('download', { timeout: 30000, predicate: d => /^labels/.test(d.suggestedFilename()) }),
      page.getByRole('button', { name: /download labels\.pdf/i }).click(),
    ]);
    const file = path.join(shots, '..', download.suggestedFilename());
    await download.saveAs(file);
    const bytes = fs.readFileSync(file);
    check('labels download is a 2-page A4 PDF', bytes.subarray(0, 5).toString() === '%PDF-' && (bytes.toString('latin1').match(/\/Type\s*\/Page\b/g) || []).length === 2 && bytes.includes('/MediaBox'), download.suggestedFilename());
    check('labels fetches nothing from outside', external.length === externalBefore, external.slice(externalBefore).join(', '));
    await page.setViewportSize({ width: 390, height: 844 });
    await page.waitForTimeout(500);
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
    check('no horizontal overflow on mobile (labels)', overflow <= 0, overflow > 0 ? `${overflow}px too wide` : '');
    await page.screenshot({ path: path.join(shots, 'labels-mobile.png'), fullPage: true });
    await page.setViewportSize({ width: 1440, height: 1000 });
  });


  // Mail merge: a deep link, the sample (3 people, a logo), the row stepper and its live preview, a missing column
  // reported before generation, then one PDF and a ZIP of one PDF per row. Nothing is uploaded, PdfPig is not loaded.
  await step('mail merge', async () => {
    const lazyBefore = lazy.length;
    await page.goto(`${base}/MoretusPDF/mail-merge`);
    await page.getByRole('button', { name: /try with a sample/i }).first().waitFor({ timeout: 60000 });
    await page.getByRole('button', { name: /try with a sample/i }).first().click();
    await page.locator('[data-testid="merge-summary"]').waitFor({ timeout: 10000 });
    check('mail merge reads 3 rows and names the columns', /3 rows/.test(await page.locator('[data-testid="merge-summary"]').innerText()) && /\{course\}/.test(await page.locator('[data-testid="merge-summary"]').innerText()));
    await page.locator('[data-testid="merge-status"]', { hasText: 'Up to date' }).waitFor({ timeout: 30000 });
    check('mail merge previews the first row', /Row 1 of 3/.test(await page.locator('[data-testid="row-position"]').innerText()));
    await page.getByRole('button', { name: /next row/i }).click();
    check('mail merge steps to the second row', /Row 2 of 3/.test(await page.locator('[data-testid="row-position"]').innerText()));
    await page.locator('[data-testid="merge-status"]', { hasText: 'Up to date' }).waitFor({ timeout: 30000 });
    check('mail merge shows the C# of the template', /Fill\(/.test(await page.locator('section[aria-labelledby="code-heading"] code').last().innerText()));
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(500);
    await page.screenshot({ path: path.join(shots, 'mail-merge.png'), fullPage: true });

    // An unknown column is reported, and creating is refused until it is fixed.
    await page.locator('#mail-body').fill('Dear {nom}, {name}');
    await page.getByText(/columns the data does not have/i).first().waitFor({ timeout: 10000 });
    check('mail merge reports the unknown column and blocks creating', /\{nom\}/.test(await page.locator('main').innerText()) && await page.getByRole('button', { name: /^create pdf/i }).isDisabled());
    await page.locator('#mail-body').fill('Dear {name}, you scored {score}.');
    await page.getByRole('button', { name: /^create pdf/i }).waitFor({ timeout: 10000 });

    await page.getByRole('button', { name: /^create pdf/i }).click();
    await page.locator('[data-testid="merge-result"]').getByText(/3 pages/).waitFor({ timeout: 30000 });
    const [pdfDownload] = await Promise.all([
      page.waitForEvent('download', { timeout: 30000, predicate: d => /^merged\.pdf$/.test(d.suggestedFilename()) }),
      page.getByRole('button', { name: /download merged\.pdf/i }).click(),
    ]);
    const pdfFile = path.join(shots, '..', 'merged.pdf');
    await pdfDownload.saveAs(pdfFile);
    check('mail merge download is a PDF', fs.readFileSync(pdfFile).subarray(0, 5).toString() === '%PDF-');

    await page.getByLabel('Make').selectOption({ label: 'A ZIP with one PDF per row' });
    await page.getByRole('button', { name: /^create zip/i }).click();
    await page.locator('[data-testid="merge-result"]').getByText(/3 PDFs in a ZIP/).waitFor({ timeout: 30000 });
    const [zipDownload] = await Promise.all([
      page.waitForEvent('download', { timeout: 30000, predicate: d => /^merged\.zip$/.test(d.suggestedFilename()) }),
      page.getByRole('button', { name: /download merged\.zip/i }).click(),
    ]);
    const zipFile = path.join(shots, '..', 'merged.zip');
    await zipDownload.saveAs(zipFile);
    const entries = require('child_process').execFileSync('unzip', ['-Z1', zipFile]).toString().trim().split('\n');
    check('mail merge ZIP has one PDF per row named from the column', entries.length === 3 && entries[0] === 'Ada Lovelace.pdf' && entries[2] === 'Linus T-orvalds.pdf', entries.join(' | '));
    check('mail merge does not load PdfPig', lazy.length === lazyBefore, lazy.slice(lazyBefore).join(', '));
    await page.setViewportSize({ width: 390, height: 844 });
    await page.waitForTimeout(500);
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
    check('no horizontal overflow on mobile (mail merge)', overflow <= 0, overflow > 0 ? `${overflow}px too wide` : '');
    await page.screenshot({ path: path.join(shots, 'mail-merge-mobile.png'), fullPage: true });
    await page.setViewportSize({ width: 1440, height: 1000 });
  });

  // Markdown to PDF, through a deep link (markdown-to-pdf.html): the router loads Markdig first, the sample is typeset
  // on its own, an edit regenerates the preview, an image becomes a placeholder and nothing leaves the page.
  await step('markdown to pdf', async () => {
    const lazyBefore = lazy.length;
    const externalBefore = external.length;
    await page.goto(`${base}/MoretusPDF/markdown-to-pdf`);
    const editor = page.locator('#markdown-input');
    await editor.waitFor({ timeout: 60000 });
    const status = page.locator('[data-testid="markdown-status"]');
    await status.filter({ hasText: 'Up to date' }).waitFor({ timeout: 60000 });
    check('markdown to pdf fetches Markdig on its own route', markdig.some(f => /^Markdig\./.test(f)), markdig.join(', '));
    check('markdown to pdf does not load PdfPig', lazy.length === lazyBefore, lazy.slice(lazyBefore).join(', '));
    check('markdown to pdf typesets the sample and shows its statistics', (await editor.inputValue()).startsWith('# Release notes') && (await page.locator('[data-testid="generation-stats"]').count()) === 1);
    check('markdown to pdf says the sample image is a placeholder', /1 image is shown as a placeholder/.test(await page.locator('[data-testid="markdown-images"]').innerText()));
    check('markdown to pdf states that images are not loaded', /Images are not loaded/.test(await page.locator('#images-notice').innerText()));
    await editor.fill('# Edited\n\nSee [docs](https://example.com/docs).\n\n| a | b |\n|---|---|\n| 1 | 2 |\n\n![one](https://example.com/one.png) ![two](https://example.com/two.png)');
    await page.getByText(/2 images are shown as a placeholder/).waitFor({ timeout: 30000 });
    await status.filter({ hasText: 'Up to date' }).waitFor({ timeout: 30000 });
    check('markdown to pdf regenerates after an edit and makes no request for the images', !external.slice(externalBefore).some(u => /example\.com/.test(u)), external.slice(externalBefore).join(', '));
    check('markdown to pdf shows the C# panel', /Markdown\.Parse/.test(await page.locator('section[aria-labelledby="code-heading"] code').innerText()));
    await page.getByLabel('Page size').selectOption({ label: 'Letter' });
    await page.waitForFunction(() => /PageSizes\.Letter/.test(document.querySelector('section[aria-labelledby="code-heading"] code').textContent));
    await status.filter({ hasText: 'Up to date' }).waitFor({ timeout: 30000 });
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(500);
    await page.screenshot({ path: path.join(shots, 'markdown-to-pdf.png'), fullPage: true });
    const [download] = await Promise.all([
      page.waitForEvent('download', { timeout: 30000, predicate: d => /^document/.test(d.suggestedFilename()) }),
      page.getByRole('button', { name: /download document\.pdf/i }).click(),
    ]);
    const file = path.join(shots, '..', download.suggestedFilename());
    await download.saveAs(file);
    const bytes = fs.readFileSync(file);
    check('markdown to pdf download is a Letter PDF with a link', bytes.subarray(0, 5).toString() === '%PDF-' && bytes.includes('/MediaBox') && bytes.includes('https://example.com/docs'), download.suggestedFilename());
    await editor.fill('');
    await page.getByText(/0 of 200,000 characters/).waitFor({ timeout: 10000 });
    await status.filter({ hasText: 'Up to date' }).waitFor({ timeout: 30000 });
    check('markdown to pdf still makes a PDF from an empty text', (await page.locator('[data-testid="generation-stats"]').count()) === 1);
    await page.getByRole('button', { name: 'Sample' }).click();
    await status.filter({ hasText: 'Up to date' }).waitFor({ timeout: 30000 });
    await page.setViewportSize({ width: 390, height: 844 });
    await page.waitForTimeout(500);
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
    check('no horizontal overflow on mobile (markdown to pdf)', overflow <= 0, overflow > 0 ? `${overflow}px too wide` : '');
    await page.screenshot({ path: path.join(shots, 'markdown-to-pdf-mobile.png'), fullPage: true });
    await page.setViewportSize({ width: 1440, height: 1000 });
  });

  // Page layout, through a deep link (page-layout.html): the sample has 5 pages, so 4-up makes 2 sheets and the
  // booklet pads it to 8 slots (3 blank). Nothing is uploaded: the layout runs in the page.
  await step('page layout', async () => {
    await page.goto(`${base}/MoretusPDF/page-layout`);
    await page.getByRole('button', { name: /sample pdf/i }).first().waitFor({ timeout: 60000 });
    await page.getByRole('button', { name: /sample pdf/i }).first().click();
    await page.getByText(/sample-5-pages\.pdf/).first().waitFor({ timeout: 30000 });
    await page.getByRole('button', { name: /^lay out pages/i }).first().click();
    await page.getByText(/5 pages laid out on 2 sheets/).first().waitFor({ timeout: 30000 });
    check('page layout 4-up lays the 5-page sample out on 2 sheets', true);
    check('page layout says that links and forms are not kept', (await page.locator('#layout-notice').innerText()).toLowerCase().includes('links, form fields'));
    await page.waitForTimeout(1500);
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(300); await page.screenshot({ path: path.join(shots, 'page-layout.png'), fullPage: true });
    await page.getByRole('radio', { name: 'Booklet' }).check();
    await page.getByRole('button', { name: /^lay out pages/i }).first().click();
    await page.getByText(/5 pages laid out on 4 sides \(3 blank\), printed on 2 sheets/).first().waitFor({ timeout: 30000 });
    check('page layout booklet pads 5 pages to 8 slots (3 blank)', true);
    const [download] = await Promise.all([
      page.waitForEvent('download', { timeout: 30000, predicate: d => /booklet\.pdf$/.test(d.suggestedFilename()) }),
      page.getByRole('button', { name: /^download/i }).first().click(),
    ]);
    const file = path.join(shots, '..', download.suggestedFilename());
    await download.saveAs(file);
    check('page layout download is a PDF', fs.readFileSync(file).subarray(0, 5).toString() === '%PDF-', download.suggestedFilename());
    await page.getByRole('radio', { name: 'Fit to paper' }).check();
    await page.getByRole('button', { name: /^lay out pages/i }).first().click();
    await page.getByText(/5 pages laid out on 5 sheets/).first().waitFor({ timeout: 30000 });
    check('page layout fit keeps one sheet per page', true);
    await page.setViewportSize({ width: 390, height: 844 });
    await page.waitForTimeout(400);
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
    check('no horizontal overflow on mobile (page layout)', overflow <= 0, overflow > 0 ? `${overflow}px too wide` : '');
    await page.screenshot({ path: path.join(shots, 'page-layout-mobile.png'), fullPage: true });
    await page.setViewportSize({ width: 1440, height: 1000 });
  });

  // Page numbers, through a deep link (page-numbers.html): the sample PDF is numbered, the notice about lost links
  // stays visible before and after, and the download is a PDF.
  await step('page numbers', async () => {
    await page.goto(`${base}/MoretusPDF/page-numbers`);
    const sample = page.getByRole('button', { name: /sample pdf/i }).first();
    await sample.waitFor({ timeout: 60000 });
    const notice = page.locator('#redraw-notice');
    check('page numbers: the notice about links, forms and annotations is visible before', await notice.isVisible() && /links, form fields and annotations/.test(await notice.innerText()));
    await page.waitForFunction(() => { const b = [...document.querySelectorAll('button')].find(x => /sample pdf/i.test(x.textContent)); return b && !b.disabled; }, null, { timeout: 60000 });
    await sample.click();
    await page.getByTestId('source-info').getByText(/5 pages/).waitFor({ timeout: 30000 });
    await page.getByRole('button', { name: /add page numbers/i }).first().click();
    await page.getByText(/Numbered 5 pages/).waitFor({ timeout: 30000 });
    await page.waitForTimeout(1500);
    check('page numbers: the notice stays visible after', await notice.isVisible());
    check('page numbers: the C# panel shows the code for the settings', /PdfPage\(source, pageNumber\)/.test(await page.locator('main').innerText()));
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(300); await page.screenshot({ path: path.join(shots, 'page-numbers.png'), fullPage: true });
    const [download] = await Promise.all([
      page.waitForEvent('download', { timeout: 30000, predicate: d => /-numbered\.pdf$/.test(d.suggestedFilename()) }),
      page.getByRole('button', { name: /^download/i }).first().click(),
    ]);
    const file = path.join(shots, '..', download.suggestedFilename());
    await download.saveAs(file);
    check('page numbers: the download is a PDF', fs.readFileSync(file).subarray(0, 5).toString() === '%PDF-', download.suggestedFilename());
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
    check('page numbers: no horizontal overflow', overflow <= 0, `${overflow}px`);
    await page.setViewportSize({ width: 390, height: 844 });
    await page.waitForTimeout(600);
    const mobileOverflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
    check('page numbers: no horizontal overflow on mobile', mobileOverflow <= 0, `${mobileOverflow}px`);
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(300); await page.screenshot({ path: path.join(shots, 'page-numbers-mobile.png'), fullPage: true });
    await page.setViewportSize({ width: 1440, height: 1000 });
  });

  // "Continue with...": the invoice goes to Merge through the in-memory workspace, without a download; then the drop
  // zone takes a PDF and turns a file of another type away, by name.
  await step('continue with', async () => {
    await page.goto(`${base}/MoretusPDF/invoice`);
    await page.waitForFunction(() => /\d+ ms/.test(document.querySelector('[data-testid="generation-stats"]')?.innerText ?? ''), null, { timeout: 60000 });
    // An out-of-date PDF is not sent: with the live preview off, an edit disables "Continue with" until the update.
    const summary = page.locator('summary', { hasText: 'Continue with' });
    const liveSwitch = page.getByLabel('Live preview');
    const bic = page.getByLabel('BIC').first();
    const bicValue = await bic.inputValue();
    await liveSwitch.uncheck();
    await bic.fill(`${bicValue}X`);
    await bic.press('Tab');
    const staleDisabled = await page.waitForFunction(() => document.querySelector('summary[aria-disabled="true"]'), null, { timeout: 10000 }).then(() => true, () => false);
    await bic.fill(bicValue);
    await bic.press('Tab');
    await liveSwitch.check();
    const freshEnabled = await page.waitForFunction(() => [...document.querySelectorAll('summary')].some(s => /Continue with/.test(s.textContent) && !s.hasAttribute('aria-disabled')), null, { timeout: 60000 }).then(() => true, () => false);
    check('"Continue with" waits for an up-to-date PDF', staleDisabled && freshEnabled, `stale disabled: ${staleDisabled}, fresh enabled: ${freshEnabled}`);
    const downloads = [];
    page.on('download', d => downloads.push(d.suggestedFilename()));
    await summary.click();
    const targets = await page.locator('details[open] .dropdown-content button').allInnerTexts();
    check('"Continue with" lists only the tools that take a PDF', targets.length === 10 && ['Merge PDFs', 'Organize pages', 'Inspect PDF', 'Page layout', 'Metadata', 'Page numbers', 'Watermark and sign', 'Protect PDF', 'Fill PDF forms', 'Digital signatures'].every(name => targets.some(t => t.includes(name))), targets.join(' | '));
    await page.locator('details[open] .dropdown-content button', { hasText: 'Merge PDFs' }).click();
    await page.locator('#files-heading').waitFor({ timeout: 60000 });
    const files = await page.locator('section[aria-labelledby="files-heading"] ol > li p.truncate').allInnerTexts();
    check('the merge page receives the invoice without a download', files.length === 1 && /^invoice-.*\.pdf$/.test(files[0]) && downloads.length === 0,
      `${files.join(' | ')}; downloads: ${downloads.length}`);

    // The picker opens from the keyboard: the drop zone is a native file input.
    const dropInput = page.locator('input[name="pdf-files"]');
    await dropInput.focus();
    const focused = await page.waitForFunction(() => document.activeElement?.getAttribute('name') === 'pdf-files', null, { timeout: 10000 }).then(() => true, () => false);
    // A loaded runner can swallow the first key press while the page is still settling after the hand-over (the
    // picker then never opens although the input has the focus), so the press is repeated, each with its own wait.
    let chooser = null;
    for (let attempt = 0; attempt < 4 && !chooser; attempt++) {
      await page.waitForFunction(() => { const i = document.querySelector('input[name="pdf-files"]'); return i && !i.disabled && document.activeElement === i; }, null, { timeout: 10000 }).catch(() => dropInput.focus());
      chooser = await Promise.all([page.waitForEvent('filechooser', { timeout: 5000 }), page.keyboard.press('Enter')]).then(([c]) => c, () => null);
    }
    check('Enter on the drop zone opens the file picker', focused && !!chooser && chooser.isMultiple(), `focused: ${focused}, picker: ${!!chooser}`);

    const pdfFile = fs.readdirSync(path.join(shots, '..')).find(f => /^invoice-.*\.pdf$/.test(f));
    await page.locator('input[name="pdf-files"]').setInputFiles([
      { name: pdfFile, mimeType: 'application/pdf', buffer: fs.readFileSync(path.join(shots, '..', pdfFile)) },
      { name: 'notes.txt', mimeType: 'text/plain', buffer: Buffer.from('not a pdf') },
    ]);
    await page.getByText('One file was not added').waitFor({ timeout: 10000 });
    const added = await page.locator('[data-testid="drop-zone-added"]').innerText();
    check('the drop zone takes the PDF and shows its size', added.includes(`${pdfFile} (`) && /\(\d[\d.,]* (bytes|KB|MB)\)/.test(added), added);
    check('the drop zone names the file it turned away', await page.getByText('notes.txt is not a PDF file.').isVisible());
    check('the merge list holds both PDFs', (await page.locator('section[aria-labelledby="files-heading"] ol > li').count()) === 2);
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(300); await page.screenshot({ path: path.join(shots, 'merge-received.png'), fullPage: true });
    // The cap counts the files already there: 2 held, 29 picked, 28 fit.
    const pdfBytes = fs.readFileSync(path.join(shots, '..', pdfFile));
    await dropInput.setInputFiles(Array.from({ length: 29 }, (_, i) => ({ name: `copy-${i + 1}.pdf`, mimeType: 'application/pdf', buffer: pdfBytes })));
    await page.getByText('1 more file was left out').waitFor({ timeout: 30000 });
    check('the drop zone keeps the merge under 30 files and says how many it left out', (await page.locator('section[aria-labelledby="files-heading"] ol > li').count()) === 30);
    await page.getByRole('button', { name: 'Clear', exact: true }).click();
    check('Clear also clears the drop zone messages', (await page.getByText('1 more file was left out').count()) === 0 && (await page.locator('[data-testid="drop-zone-added"]').count()) === 0);
  });

  // Watermark and sign: a text watermark on a page range, then a signature drawn on the pad (with touch-sized input) and
  // placed at a preset position, then a typed one. Nothing leaves the page.
  await step('watermark and sign', async () => {
    const stampedPdf = async () => {
      const [download] = await Promise.all([
        page.waitForEvent('download', { timeout: 30000 }),
        page.getByRole('button', { name: /^download$/i }).first().click(),
      ]);
      const file = path.join(shots, '..', 'stamped-' + Date.now() + '.pdf');
      await download.saveAs(file);
      return { file, name: download.suggestedFilename(), bytes: fs.readFileSync(file) };
    };
    const padFetched = () => pwa.hits.filter(u => /signaturepad\.js$/.test(u)).length;
    const padBefore = padFetched();
    await page.goto(`${base}/MoretusPDF/watermark`);
    await page.getByRole('button', { name: /sample pdf/i }).waitFor({ timeout: 60000 });
    await page.waitForFunction(() => !document.querySelector('button.btn-ghost[disabled]'), null, { timeout: 60000 });
    await page.getByRole('button', { name: /sample pdf/i }).click();
    await page.locator('[data-testid="source-info"]').waitFor({ timeout: 30000 });
    check('watermark page states that a visual signature is not a digital one',
      /not a digital signature/i.test(await page.locator('#stamp-notice').innerText()) && /links, form fields and annotations/i.test(await page.locator('#stamp-notice').innerText()));
    check('the page-range error names the problem', await (async () => {
      await page.locator('#pages').fill('1-9');
      const text = await page.locator('#pages-error').innerText();
      const disabled = await page.locator('#apply').isDisabled();
      await page.locator('#pages').fill('1-2');
      return /Page 9 does not exist/.test(text) && disabled;
    })());
    await page.locator('#apply').click();
    await page.waitForFunction(() => /Stamped 2 pages of 3/.test(document.body.innerText), null, { timeout: 60000 });
    const watermark = await stampedPdf();
    check('the watermark download is a PDF named after the source', watermark.bytes.subarray(0, 5).toString() === '%PDF-' && /-stamped\.pdf$/.test(watermark.name), watermark.name);
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(800);
    await page.screenshot({ path: path.join(shots, 'watermark.png'), fullPage: true });

    // The pad: nothing to apply while empty; strokes with touch-like pointer input; undo and clear.
    await page.locator('#mode-sign').click();
    await page.locator('#signature-pad').waitFor({ state: 'visible', timeout: 30000 });
    await page.locator('#signature-pad[data-strokes="0"]').waitFor({ timeout: 30000 }); // the pad script has attached
    check('an empty pad cannot be applied', await page.locator('#apply').isDisabled() && /Draw your signature/.test(await page.locator('#stamp-help').innerText()));
    await page.locator('#signature-pad').scrollIntoViewIfNeeded();
    const stroke = async (points) => {
      const box = await page.locator('#signature-pad').boundingBox(); // viewport coordinates, read when drawing
      await page.mouse.move(box.x + points[0][0], box.y + points[0][1]);
      await page.mouse.down();
      for (const [x, y] of points.slice(1)) await page.mouse.move(box.x + x, box.y + y, { steps: 4 });
      await page.mouse.up();
    };
    await stroke([[20, 100], [60, 40], [100, 120], [140, 50], [200, 110]]);
    await stroke([[30, 130], [200, 130]]);
    await page.waitForFunction(() => document.querySelector('#signature-pad')?.dataset.strokes === '2', null, { timeout: 5000 });
    await page.locator('#pad-undo').click();
    await page.waitForFunction(() => document.querySelector('#signature-pad')?.dataset.strokes === '1', null, { timeout: 5000 });
    check('undo removes the last stroke and keeps the apply button on', !(await page.locator('#apply').isDisabled()));
    await page.locator('#pad-clear').click();
    await page.waitForFunction(() => document.querySelector('#signature-pad')?.dataset.strokes === '0', null, { timeout: 5000 });
    check('clear empties the pad and turns the apply button off', await page.locator('#apply').isDisabled());
    await stroke([[20, 100], [60, 40], [100, 120], [140, 50], [200, 110]]);
    await page.locator('[data-placement="BottomLeft"]').click();
    await page.locator('#pages').fill('3');
    await page.locator('#apply').click();
    await page.waitForFunction(() => /Stamped 1 page of 3/.test(document.body.innerText), null, { timeout: 60000 });
    const signed = await stampedPdf();
    check('the drawn signature is stamped as an image on the chosen page', signed.bytes.subarray(0, 5).toString() === '%PDF-' && signed.bytes.includes('/Subtype /Image') && !watermark.bytes.includes('/Subtype /Image'), `${signed.bytes.length} bytes`);
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(800);
    await page.screenshot({ path: path.join(shots, 'sign.png'), fullPage: true });

    // Leaving the Sign mode drops the pad; coming back gives a fresh one that takes strokes again.
    await page.locator('#mode-watermark').click();
    await page.locator('#mode-sign').click();
    await page.locator('#signature-pad[data-strokes="0"]').waitFor({ timeout: 30000 });
    await page.locator('#signature-pad').scrollIntoViewIfNeeded();
    await stroke([[20, 100], [100, 40], [180, 110]]);
    await page.waitForFunction(() => document.querySelector('#signature-pad')?.dataset.strokes === '1', null, { timeout: 5000 });
    check('the pad still takes strokes after a trip to the Watermark mode', !(await page.locator('#apply').isDisabled()));

    await page.locator('#kind-type').click();
    await page.getByLabel('Your signature', { exact: true }).fill('Jane Doe');
    check('a typed signature previews and can be applied', (await page.locator('#signature-preview').innerText()) === 'Jane Doe' && !(await page.locator('#apply').isDisabled()));
    await page.locator('#apply').click();
    await page.waitForFunction(() => /Stamped 1 page of 3/.test(document.body.innerText) && document.querySelector('#apply') && !document.querySelector('#apply').disabled, null, { timeout: 60000 });
    const typed = await stampedPdf();
    check('the typed signature download is a PDF', typed.bytes.subarray(0, 5).toString() === '%PDF-', `${typed.bytes.length} bytes`);
    check('the signature pad script is fetched only once the Sign mode is shown', padBefore === 0 && padFetched() >= 1, `before: ${padBefore}, after: ${padFetched()}`);
  });

  // The pad with touch input at a phone's width: touch events (CDP), touch-sized buttons, no horizontal overflow.
  await step('watermark and sign on mobile', async () => {
    const touchContext = await browser.newContext({ viewport: { width: 390, height: 844 }, hasTouch: true, isMobile: true, deviceScaleFactor: 2, acceptDownloads: true });
    try {
      const mobile = await touchContext.newPage();
      await mobile.goto(`${base}/MoretusPDF/watermark`);
      await mobile.getByRole('button', { name: /sample pdf/i }).waitFor({ timeout: 60000 });
      await mobile.waitForFunction(() => !document.querySelector('button.btn-ghost[disabled]'), null, { timeout: 60000 });
      await mobile.getByRole('button', { name: /sample pdf/i }).click();
      await mobile.locator('[data-testid="source-info"]').waitFor({ timeout: 30000 });
      await mobile.locator('#mode-sign').tap();
      await mobile.locator('#signature-pad[data-strokes="0"]').waitFor({ timeout: 30000 });
      await mobile.locator('#signature-pad').scrollIntoViewIfNeeded();
      const box = await mobile.locator('#signature-pad').boundingBox();
      const cdp = await touchContext.newCDPSession(mobile);
      const points = [[20, 100], [50, 40], [90, 120], [130, 50], [190, 110], [250, 60]];
      const touch = (type, pt) => cdp.send('Input.dispatchTouchEvent', { type, touchPoints: type === 'touchEnd' ? [] : [{ x: box.x + pt[0], y: box.y + pt[1] }] });
      // Drawn at a hand's pace, and the finger rests before it lifts. Six moves sent back to back and lifted at full
      // speed are a flick: Chromium on Linux starts a fling, and the next tap (on Apply) only stops that fling, with no
      // click, so the stamp never starts.
      await touch('touchStart', points[0]);
      for (const pt of points.slice(1)) { await mobile.waitForTimeout(30); await touch('touchMove', pt); }
      await mobile.waitForTimeout(250);
      await touch('touchMove', points[points.length - 1]);
      await touch('touchEnd', points[0]);
      await mobile.waitForFunction(() => document.querySelector('#signature-pad')?.dataset.strokes === '1', null, { timeout: 5000 });
      const sizes = await mobile.evaluate(() => ['pad-undo', 'pad-clear', 'apply'].map(id => document.getElementById(id).getBoundingClientRect().height));
      check('a touch stroke is drawn on the pad and the buttons are touch sized', sizes.every(h => h >= 40), sizes.join(' '));
      check('no horizontal overflow on mobile (watermark)', (await mobile.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)) <= 0);
      await mobile.screenshot({ path: path.join(shots, 'watermark-mobile.png') });
      await mobile.locator('#apply').tap();
      await mobile.waitForFunction(() => /Stamped \d+ pages? of 3/.test(document.body.innerText), null, { timeout: 60000 });
      check('a touch-drawn signature can be applied', (await mobile.locator('#apply').isEnabled()) && (await mobile.locator('[data-testid="generation-stats"]').count()) > 0);
    } finally {
      await touchContext.close();
    }
  });

  // The app keeps the head in step: once it runs, each route has one canonical URL and its own title, also after an
  // in-app navigation, and the heading it renders is the one the static entry point showed.
  await step('head in step', async () => {
    const headNow = () => page.evaluate(() => ({
      title: document.title,
      canonical: [...document.querySelectorAll('link[rel="canonical"]')].map(l => l.getAttribute('href')),
      descriptions: document.querySelectorAll('meta[name="description"]').length,
      ogUrl: [...document.querySelectorAll('meta[property="og:url"]')].map(m => m.getAttribute('content')),
      description: document.querySelector('meta[name="description"]')?.getAttribute('content'),
      ogTitle: document.querySelector('meta[property="og:title"]')?.getAttribute('content'),
      h1: document.querySelector('h1')?.textContent.trim(),
      h1Box: (({ x, y }) => ({ x, y }))(document.querySelector('h1').getBoundingClientRect()),
    }));
    for (const route of routes) {
      await page.goto(`${base}/MoretusPDF/${route}`);
      await booted();
      await page.waitForFunction(() => !document.querySelector('head [data-site-head]'), null, { timeout: 10000 });
      const head = await headNow();
      const before = staticHead[route] ?? {};
      check(`/${route} after boot: one canonical, its own, same heading`, head.canonical.length === 1 && head.canonical[0] === siteUrl + route
        && head.ogUrl.length === 1 && head.ogUrl[0] === siteUrl + route && head.descriptions === 1 && head.h1 === before.h1, JSON.stringify(head));
      check(`/${route} after boot: the same title, description and og:title as the static page`, head.title === before.title
        && head.description === before.description && head.ogTitle === before.og?.['og:title'], `${head.title} | ${head.ogTitle}`);
      check(`/${route} after boot: the heading has not moved`, head.h1Box.x === before.h1Box?.x && head.h1Box.y === before.h1Box?.y,
        `${JSON.stringify(before.h1Box)} -> ${JSON.stringify(head.h1Box)}`);
    }
    await page.goto(`${base}/MoretusPDF/`);
    await booted();
    const before = await headNow();
    // A marker on window survives an in-app navigation and is gone after a document load.
    await page.evaluate(() => { window.inAppNavigation = true; });
    await page.locator('header').getByRole('button', { name: 'Tools', exact: true }).click();
    await page.locator('#tools-menu a[href="invoice"]').click();
    await page.waitForFunction(title => document.title !== title, before.title, { timeout: 10000 });
    const after = await headNow();
    const inApp = await page.evaluate(() => window.inAppNavigation === true);
    check('in-app navigation updates the title, canonical and og:url', inApp && after.title === staticHead.invoice?.title && after.canonical.length === 1
      && after.canonical[0] === `${siteUrl}invoice` && after.ogUrl.join() === `${siteUrl}invoice`, `${inApp ? 'in-app' : 'DOCUMENT LOAD'}: ${before.title} -> ${after.title}`);
  });

  // The French and Dutch pages once the app runs: the same head and heading as their static page, still in their
  // language, no console error, and no text that is a resource key (a missing translation shows its key) or the
  // English text of a key the language translates. Code, file names and product names are not interface text.
  const visibleTexts = () => page.evaluate(() => {
    const lang = document.documentElement.lang;
    const skipped = el => !!el.closest('code, pre, kbd, samp, script, style, textarea, [translate="no"]')
      || (el.closest('[lang]')?.getAttribute('lang') ?? lang) !== lang;
    const shown = el => (el.closest('option') ? el.closest('select') : el).checkVisibility({ visibilityProperty: true });
    const texts = [];
    const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
    for (let node = walker.nextNode(); node; node = walker.nextNode()) {
      const el = node.parentElement;
      const text = node.textContent.replace(/\s+/g, ' ').trim();
      if (text && el && !skipped(el) && shown(el)) texts.push(text);
    }
    for (const el of document.body.querySelectorAll('[aria-label], [title], [placeholder], img[alt]')) {
      if (skipped(el) || !shown(el)) continue;
      for (const name of ['aria-label', 'title', 'placeholder', 'alt']) {
        const text = el.getAttribute(name)?.replace(/\s+/g, ' ').trim();
        if (text) texts.push(text);
      }
    }
    return texts;
  });
  // A key is dotted PascalCase (Files.Heading); a file name (Program.cs) ends with a lower-case extension.
  const looksLikeKey = text => /^[A-Z][A-Za-z0-9]*(\.[A-Za-z0-9]+)+$/.test(text) && !/\.[a-z0-9]+$/.test(text);
  await step('languages: after boot', async () => {
    const headNow = () => page.evaluate(() => ({
      lang: document.documentElement.lang,
      title: document.title,
      canonical: [...document.querySelectorAll('link[rel="canonical"]')].map(l => l.getAttribute('href')),
      alternates: [...document.querySelectorAll('link[rel="alternate"][hreflang]')].map(l => `${l.getAttribute('hreflang')}=${l.getAttribute('href')}`),
      robots: document.querySelector('meta[name="robots"]')?.getAttribute('content') ?? null,
      h1: document.querySelector('h1')?.textContent.trim(),
      h1Box: (({ x, y }) => ({ x, y }))(document.querySelector('h1').getBoundingClientRect()),
    }));
    for (const language of languages) {
      for (const route of routes) {
        const localized = inLanguage(language, route);
        const errorsBefore = consoleErrors.length;
        await page.goto(`${base}/MoretusPDF/${localized}`);
        await booted();
        await page.waitForFunction(() => !document.querySelector('head [data-site-head]'), null, { timeout: 10000 });
        await settle();
        const head = await headNow();
        const before = languageHead[localized] ?? {};
        const name = `/${localized}`;
        check(`${name} after boot: one canonical, its own, the four alternates, same heading and title, lang ${language}`, head.lang === language
          && head.canonical.length === 1 && head.canonical[0] === siteUrl + localized && JSON.stringify(head.alternates) === JSON.stringify(alternatesOf(route))
          && head.robots === null && head.h1 === before.h1 && head.title === before.title, JSON.stringify(head));
        check(`${name} after boot: the heading has not moved`, head.h1Box.x === before.h1Box?.x && head.h1Box.y === before.h1Box?.y,
          `${JSON.stringify(before.h1Box)} -> ${JSON.stringify(head.h1Box)}`);
        const texts = await visibleTexts();
        const keys = [...new Set(texts.filter(looksLikeKey))];
        const english = new Set(source.leaks[language][route] ?? []);
        const leaked = [...new Set(texts.filter(text => english.has(text)))];
        check(`${name} after boot: no resource key and no English interface text`, keys.length === 0 && leaked.length === 0,
          [...keys.map(k => `key ${k}`), ...leaked.map(t => `"${t}"`)].slice(0, 8).join(' | '));
        check(`${name} after boot: no console error`, consoleErrors.length === errorsBefore, consoleErrors.slice(errorsBefore, errorsBefore + 2).join(' | '));
        if (route === '' || route === 'merge') {
          await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(300);
          await page.screenshot({ path: path.join(shots, `${language}-${route || 'home'}.png`), fullPage: true });
        }
      }
    }
    // The same pages on a phone.
    await page.setViewportSize({ width: 390, height: 844 });
    try {
      for (const language of languages) {
        for (const route of ['', 'merge']) {
          await page.goto(`${base}/MoretusPDF/${inLanguage(language, route)}`);
          await booted();
          await settle();
          const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
          check(`no horizontal overflow on mobile (/${inLanguage(language, route)})`, overflow <= 0, overflow > 0 ? `${overflow}px too wide` : '');
          await page.screenshot({ path: path.join(shots, `${language}-${route || 'home'}-mobile.png`), fullPage: true });
        }
      }
    } finally {
      await page.setViewportSize({ width: 1440, height: 1000 });
    }
  });

  // What only the languages do: each French or Dutch page fetches its own satellite assembly and nothing more (an English
  // page none) and the same lazy assemblies as in English; the switcher keeps the page, the theme and the invoice draft;
  // a French browser is offered the French site once; the menus and the palette link the tools in the page's language.
  // A context of its own (no worker, an empty cache), so what each page requests is its own.
  await step('languages: satellites, switcher, suggestion and menus', async () => {
    const own = await browser.newContext({ viewport: { width: 1440, height: 1000 }, serviceWorkers: 'block' });
    const errors = [];
    try {
      const p = await own.newPage();
      p.on('pageerror', e => errors.push(`${p.url()}: ${e.message}`));
      p.on('console', m => { if (m.type() === 'error' && !(/status of 404/.test(m.text()) && m.location().url === p.url())) errors.push(`${p.url()}: ${m.text()}`); });
      let requested = [];
      p.on('request', r => {
        const url = new URL(r.url()).pathname;
        const satellite = /\/_framework\/([a-z]{2,3}(?:-[A-Za-z0-9]+)*)\/[^/]+\.resources\./.exec(url);
        if (satellite) requested.push(`satellite:${satellite[1]}`);
        if (/\/_framework\/(?:UglyToad\.PdfPig|System\.Text\.Encoding\.CodePages)/.test(url)) requested.push('pdfpig');
        if (/\/_framework\/Markdig/.test(url)) requested.push('markdig');
      });
      const load = async (route, ready) => {
        requested = [];
        await p.goto(`${base}/MoretusPDF/${route}`);
        await booted(p);
        if (ready) await ready();
        await p.waitForTimeout(500);
        return [...new Set(requested)].sort();
      };
      const stored = () => p.evaluate(() => localStorage.getItem('moretus.lang'));
      const draftKey = 'moretuspdf-studio:invoice-draft:v1';

      // English: no satellite. Then a draft and a theme to keep across the switch.
      const invoiceReady = () => p.locator('input[id$="-description"]').first().waitFor({ timeout: 60000 });
      let got = await load('invoice', invoiceReady);
      check('an English page requests no satellite assembly', got.every(r => !r.startsWith('satellite:')), got.join(' '));
      const marker = 'Verified draft line 86';
      await p.locator('input[id$="-description"]').first().fill(marker);
      await p.locator('input[id$="-description"]').first().press('Tab');
      await p.waitForFunction(([key, text]) => (localStorage.getItem(key) ?? '').includes(text), [draftKey, marker], { timeout: 10000 });
      await p.locator('header select[name="theme"]').first().selectOption('nord');
      await p.waitForFunction(() => document.documentElement.dataset.theme === 'nord', null, { timeout: 10000 });
      const keptAcross = async () => ({
        theme: await p.evaluate(() => document.documentElement.dataset.theme),
        draft: await p.locator('input[id$="-description"]').evaluateAll((inputs, text) => inputs.some(i => i.value === text), marker),
      });

      // The switcher: /invoice -> /fr/invoice -> /invoice, the choice stored each time.
      requested = [];
      await Promise.all([p.waitForURL(/\/MoretusPDF\/fr\/invoice$/, { timeout: 30000 }), p.locator('select#language').selectOption('fr')]);
      await booted(p); await invoiceReady(); await p.waitForTimeout(500);
      got = [...new Set(requested)].sort();
      let kept = await keptAcross();
      check('the switcher opens the same page in French and stores the choice', await stored() === 'fr'
        && await p.evaluate(() => document.documentElement.lang) === 'fr' && (await p.locator('h1').first().innerText()).trim() === source.routeText['fr:/invoice'].Heading,
        `${p.url()} stored ${await stored()}`);
      check('the invoice draft and the theme survive the switch', kept.theme === 'nord' && kept.draft, JSON.stringify(kept));
      check('a French page requests the French satellite only', JSON.stringify(got.filter(r => r.startsWith('satellite:'))) === '["satellite:fr"]', got.join(' '));
      await Promise.all([p.waitForURL(/\/MoretusPDF\/invoice$/, { timeout: 30000 }), p.locator('select#language').selectOption('en')]);
      await booted(p); await invoiceReady();
      kept = await keptAcross();
      check('the switcher goes back to English and stores it', await stored() === 'en' && await p.evaluate(() => document.documentElement.lang) === 'en'
        && kept.theme === 'nord' && kept.draft, `${p.url()} stored ${await stored()} ${JSON.stringify(kept)}`);

      // Lazy loading in French and Dutch, as in English.
      got = await load('fr/merge', () => p.locator('[name="pdf-files"]').first().waitFor({ state: 'attached', timeout: 60000 }));
      check('/fr/merge fetches PdfPig and its French satellite, nothing else lazy', got.includes('pdfpig') && !got.includes('markdig')
        && JSON.stringify(got.filter(r => r.startsWith('satellite:'))) === '["satellite:fr"]', got.join(' '));
      got = await load('nl/markdown-to-pdf', () => p.locator('#markdown-input').waitFor({ timeout: 60000 }));
      check('/nl/markdown-to-pdf fetches Markdig and its Dutch satellite, not PdfPig', got.includes('markdig') && !got.includes('pdfpig')
        && JSON.stringify(got.filter(r => r.startsWith('satellite:'))) === '["satellite:nl"]', got.join(' '));

      // The menus and the palette, in French: every tool, linked in French.
      const tools = routes.filter(r => r !== '');
      await load('fr/');
      await p.locator('header button[popovertarget="tools-menu"]').click();
      const menu = await p.locator('#tools-menu a[href]').evaluateAll(as => as.map(a => a.getAttribute('href')));
      check('the French Tools menu links every tool in French', JSON.stringify([...menu].sort()) === JSON.stringify(tools.map(t => `fr/${t}`).sort()), menu.join(' '));
      await p.keyboard.press('Escape');
      await p.keyboard.press('Control+k');
      const options = p.locator('#palette-results [role="option"]');
      await options.first().waitFor({ timeout: 10000 });
      const titles = await options.allInnerTexts();
      check('the French palette lists every tool by its French title', titles.length === tools.length
        && Object.values(source.toolTitles.fr).every(title => titles.some(t => t.includes(title))), titles.map(t => t.split('\n')[0]).join(' | '));
      await p.locator('#palette-results [role="option"]').first().waitFor();
      await p.keyboard.press('Enter');
      await p.waitForURL(/\/MoretusPDF\/fr\/[a-z-]+$/, { timeout: 10000 });
      check('the French palette opens the tool in French', /\/MoretusPDF\/fr\/[a-z-]+$/.test(p.url()), p.url());

      // The French palette still finds a tool by its English name: "merge" lists the French Merge title.
      await load('fr/');
      await p.keyboard.press('Control+k');
      await p.locator('#palette-input').waitFor({ timeout: 10000 });
      await p.locator('#palette-input').fill('merge');
      const mergeTitle = source.toolTitles.fr.Merge;
      const foundMerge = await p.waitForFunction(title => [...document.querySelectorAll('#palette-results [role="option"]')].some(o => o.innerText.includes(title)),
        mergeTitle, { timeout: 10000 }).then(() => true, () => false);
      const searched = await options.allInnerTexts();
      check('the French palette finds a tool by its English keyword ("merge")', !!mergeTitle && foundMerge, searched.map(t => t.split('\n')[0]).join(' | '));
      await p.keyboard.press('Escape');

      // "Continuer avec…" on the French invoice hands the PDF to the French Merge page.
      await load('fr/invoice', invoiceReady);
      await p.waitForFunction(() => /\d+ ms/.test(document.querySelector('[data-testid="generation-stats"]')?.innerText ?? ''), null, { timeout: 60000 });
      await p.waitForFunction(() => [...document.querySelectorAll('summary')].some(s => /Continuer avec/.test(s.textContent) && !s.hasAttribute('aria-disabled')), null, { timeout: 60000 });
      await p.locator('summary', { hasText: 'Continuer avec' }).click();
      await p.locator('details[open] .dropdown-content button', { hasText: mergeTitle }).click();
      await p.waitForURL(/\/MoretusPDF\/fr\/merge$/, { timeout: 30000 }).catch(() => {});
      await p.locator('#files-heading').waitFor({ timeout: 60000 }).catch(() => {});
      const handed = await p.locator('section[aria-labelledby="files-heading"] ol > li p.truncate').allInnerTexts();
      check('"Continuer avec…" opens the French Merge page with the invoice', /\/MoretusPDF\/fr\/merge$/.test(p.url())
        && handed.length === 1 && /^invoice-.*\.pdf$/.test(handed[0]), `${p.url()}: ${handed.join(' | ')}`);

      // A dropped file's size, in French: a decimal comma (41,9 KB), not a point.
      const frPdf = fs.readdirSync(path.join(shots, '..')).find(f => /^invoice-.*\.pdf$/.test(f));
      let frAdded = '';
      if (frPdf) {
        await p.locator('input[name="pdf-files"]').setInputFiles([
          { name: frPdf, mimeType: 'application/pdf', buffer: fs.readFileSync(path.join(shots, '..', frPdf)) },
        ]);
        await p.waitForFunction(name => (document.querySelector('[data-testid="drop-zone-added"]')?.innerText ?? '').includes(name), frPdf, { timeout: 10000 }).catch(() => {});
        frAdded = await p.locator('[data-testid="drop-zone-added"]').innerText().catch(() => '');
      }
      check('the French drop zone writes the size with a decimal comma', !!frPdf && frAdded.includes(frPdf)
        && /\d+,\d\s?(KB|MB)/.test(frAdded) && !/\d\.\d\s?(KB|MB)/.test(frAdded), frAdded || 'no invoice PDF to drop');
      await p.setViewportSize({ width: 390, height: 844 });
      await load('fr/');
      await p.locator('button[aria-controls="mobile-nav"]').click();
      const mobile = await p.locator('#mobile-nav a[href]').evaluateAll(as => as.map(a => a.getAttribute('href')));
      check('the French mobile menu links home and every tool in French', mobile.includes('fr/') && tools.every(t => mobile.includes(`fr/${t}`))
        && mobile.every(h => h.startsWith('fr/')), mobile.join(' '));
      await p.screenshot({ path: path.join(shots, 'fr-home-mobile-menu.png') });
      await p.setViewportSize({ width: 1440, height: 1000 });
      check('no console error in the language checks', errors.length === 0, errors.slice(0, 3).join(' | '));
    } finally {
      await own.close();
    }

    // A browser that prefers French, on the English home page: the offer, in French, without leaving "/"; staying in
    // English stores the answer. Then a stored Dutch choice takes the bare "/" to "/nl/".
    const french = await browser.newContext({ viewport: { width: 1440, height: 1000 }, locale: 'fr-BE', serviceWorkers: 'block' });
    try {
      const p = await french.newPage();
      await p.goto(`${base}/MoretusPDF/`);
      await booted(p);
      const offer = p.locator('section[role="region"][lang="fr"]');
      await offer.waitFor({ timeout: 10000 });
      check('a French browser is offered the French site on the English home page', new URL(p.url()).pathname === '/MoretusPDF/'
        && await p.evaluate(() => document.documentElement.lang) === 'en' && /français/.test(await offer.innerText()), (await offer.innerText()).replace(/\s+/g, ' '));
      await p.screenshot({ path: path.join(shots, 'language-suggestion.png') });
      await offer.locator('button[lang="en"]').click();
      await offer.waitFor({ state: 'detached', timeout: 10000 });
      check('dismissing the offer stores the choice', await p.evaluate(() => localStorage.getItem('moretus.lang')) === 'en');
      await p.reload();
      await booted(p);
      await p.waitForTimeout(1000);
      check('the offer is not shown again', (await offer.count()) === 0);
      await p.evaluate(() => localStorage.setItem('moretus.lang', 'nl'));
      await p.goto(`${base}/MoretusPDF/`);
      await p.waitForURL(/\/MoretusPDF\/nl\/$/, { timeout: 30000 });
      await booted(p);
      check('a stored Dutch choice takes "/" to "/nl/"', await p.evaluate(() => document.documentElement.lang) === 'nl', p.url());
      await p.goto(`${base}/MoretusPDF/invoice`);
      await booted(p);
      check('a stored choice redirects nothing but "/"', new URL(p.url()).pathname === '/MoretusPDF/invoice', p.url());
    } finally {
      await french.close();
    }

    // A browser that prefers Dutch (nl-BE), on the English home page: the offer is in Dutch, and taking it opens "/nl/"
    // and stores the choice.
    const dutch = await browser.newContext({ viewport: { width: 1440, height: 1000 }, locale: 'nl-BE', serviceWorkers: 'block' });
    try {
      const p = await dutch.newPage();
      await p.goto(`${base}/MoretusPDF/`);
      await booted(p);
      const offer = p.locator('section[role="region"][lang="nl"]');
      const offered = await offer.waitFor({ timeout: 10000 }).then(() => true, () => false);
      check('a Dutch browser is offered the Dutch site on the English home page', offered && new URL(p.url()).pathname === '/MoretusPDF/', p.url());
      if (offered) {
        await Promise.all([p.waitForURL(/\/MoretusPDF\/nl\/$/, { timeout: 30000 }).catch(() => {}), offer.locator('button:not([lang="en"])').click()]);
        await booted(p);
      }
      check('taking the Dutch offer opens /nl/ and stores the choice', new URL(p.url()).pathname === '/MoretusPDF/nl/'
        && await p.evaluate(() => localStorage.getItem('moretus.lang')) === 'nl', `${p.url()} stored ${await p.evaluate(() => localStorage.getItem('moretus.lang'))}`);
    } finally {
      await dutch.close();
    }
  });

  // Page thumbnails (js/thumbnails.js + vendored pdf.js): no route hosts the component yet, so drive the module the way
  // Components/PageThumbnails.razor does, on the merged PDF. A tall list of images shows that offscreen pages wait.
  check('pdf.js and thumbnails.js are not fetched by any route', pdfjsRequests.length === 0, pdfjsRequests.join(', '));
  await step('thumbnails', async () => {
    if (!mergedFile) throw new Error('no merged PDF to render');
    const bytes = [...fs.readFileSync(mergedFile)];
    await page.goto(`${base}/MoretusPDF/`);
    await booted();
    const r = await page.evaluate(async bytes => {
      const mod = await import('./js/thumbnails.js');
      const { id, pageCount } = await mod.open(new Uint8Array(bytes));
      const host = document.createElement('div');
      host.id = 'thumb-check';
      host.style.cssText = 'position:absolute;top:0;left:0;width:200px';
      host.innerHTML = Array.from({ length: 24 }, (_, i) => `<div style="height:900px"><img data-source-page="${(i % pageCount) + 1}" alt="Page ${i + 1} of 24" style="width:160px;min-height:20px"></div>`).join('');
      document.body.append(host);
      mod.attach(id, host, 160);
      const rendered = () => host.querySelectorAll('img[data-rendered="true"]').length;
      await new Promise(done => setTimeout(done, 2500));
      const first = rendered();
      const img = host.querySelector('img');
      const probe = document.createElement('canvas');
      probe.width = img.naturalWidth; probe.height = img.naturalHeight;
      const context = probe.getContext('2d');
      context.drawImage(img, 0, 0);
      const pixels = context.getImageData(0, 0, probe.width, probe.height).data;
      let dark = 0;
      for (let i = 0; i < pixels.length; i += 4) if (pixels[i] < 128) dark++;
      host.lastElementChild.scrollIntoView();
      await new Promise(done => setTimeout(done, 2500));
      const last = host.querySelectorAll('img')[23];
      const result = { pageCount, first, afterScroll: rendered(), lastRendered: last.dataset.rendered === 'true', width: img.naturalWidth, dark };
      await mod.close(id);
      host.remove();
      return result;
    }, bytes);
    check('thumbnails render real page images', r.first > 0 && r.width >= 160 && r.dark > 100, `${r.pageCount} pages, ${r.width}px wide, ${r.dark} dark pixels`);
    check('thumbnails are lazy: offscreen pages wait for the scroll', r.first < 24 && r.lastRendered && r.afterScroll > r.first, `${r.first} of 24 drawn at first, ${r.afterScroll} after scrolling`);
    check('pdf.js, its worker and its licence are served', pdfjsRequests.includes('pdf.min.mjs') && pdfjsRequests.includes('pdf.worker.min.mjs'), [...new Set(pdfjsRequests)].join(', '));
    const licence = await page.request.get(`${base}/MoretusPDF/js/pdfjs/LICENSE.txt`);
    check('pdf.js licence ships next to it', licence.status() === 200 && /Apache License/.test(await licence.text()));
  });

  // Organize (/organize): a deep link loads PdfPig, and pdf.js waits for the first file. With the samples (a handbook
  // with links and bookmarks, a budget, a damaged scan) the thumbnails render, a page moves with the keyboard alone,
  // one turns and one goes; each export is read back with pdf.js (order, /Rotate, bookmarks), the split is a ZIP.
  const readPdf = file => page.evaluate(async bytes => {
    const pdfjs = await import('./js/pdfjs/pdf.min.mjs');
    pdfjs.GlobalWorkerOptions.workerSrc = new URL('./js/pdfjs/pdf.worker.min.mjs', document.baseURI).href;
    const task = pdfjs.getDocument({ data: new Uint8Array(bytes), isEvalSupported: false });
    const doc = await task.promise;
    const pages = [];
    for (let n = 1; n <= doc.numPages; n++) {
      const p = await doc.getPage(n);
      pages.push({ rotate: p.rotate, text: (await p.getTextContent()).items.map(i => i.str).join(' ').slice(0, 60) });
    }
    const outline = ((await doc.getOutline()) || []).map(o => o.title);
    await task.destroy();
    return { pages, outline };
  }, [...fs.readFileSync(file)]);
  // The names in a ZIP's central directory (signature PK\1\2; name length at +28, name at +46).
  const zipNames = buffer => {
    const names = [];
    for (let i = buffer.indexOf('PK\x01\x02', 0, 'latin1'); i >= 0; i = buffer.indexOf('PK\x01\x02', i + 4, 'latin1')) {
      names.push(buffer.toString('latin1', i + 46, i + 46 + buffer.readUInt16LE(i + 28)));
    }
    return names;
  };
  const saveDownload = async (name, click) => {
    const [download] = await Promise.all([page.waitForEvent('download', { timeout: 30000, predicate: d => name.test(d.suggestedFilename()) }), click()]);
    const file = path.join(shots, '..', download.suggestedFilename());
    await download.saveAs(file);
    return file;
  };
  await step('organize', async () => {
    const lazyBefore = lazy.length;
    const pdfjsBefore = pdfjsRequests.length;
    await page.goto(`${base}/MoretusPDF/organize`);
    await page.getByRole('button', { name: /sample files/i }).first().waitFor({ timeout: 60000 });
    await page.waitForFunction(() => !document.querySelector('button[disabled]')?.textContent.includes('sample files'), null, { timeout: 60000 });
    check('organize loads PdfPig and not pdf.js before a file is added', lazy.length > lazyBefore && pdfjsRequests.length === pdfjsBefore,
      `${lazy.length - lazyBefore} PdfPig/CodePages requests, ${pdfjsRequests.length - pdfjsBefore} pdf.js requests`);
    await page.getByRole('button', { name: /sample files/i }).first().click();
    const options = page.locator('#organize-pages [role="option"]');
    await options.nth(7).waitFor({ timeout: 30000 });
    await page.waitForFunction(() => document.querySelectorAll('#organize-pages img[data-rendered="true"]').length >= 4, null, { timeout: 30000 });
    const order = () => options.evaluateAll(os => os.map(o => Number(o.querySelector('img').dataset.sourcePage)));
    check('organize shows a thumbnail per page of the readable samples', (await options.count()) === 8 && pdfjsRequests.length > pdfjsBefore,
      `${await options.count()} pages, ${await page.locator('#organize-pages img[data-rendered="true"]').count()} drawn`);
    check('organize reports the damaged sample and keeps the others', await page.locator('.alert-warning', { hasText: 'scan-damaged.pdf' }).isVisible()
      && (await page.locator('ul[aria-label="Files"] > li').count()) === 2);
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(800);
    await page.screenshot({ path: path.join(shots, 'organize.png'), fullPage: true });

    // Keyboard only: focus the first page, Alt+Right moves it after the second, R turns it, End then Delete drops the last.
    await options.first().focus();
    await page.keyboard.press('Alt+ArrowRight');
    await page.waitForFunction(() => document.querySelector('#organize-pages [role="option"] img').dataset.sourcePage === '2');
    const moved = await order();
    const focused = await page.evaluate(() => document.activeElement?.querySelector('img')?.dataset.sourcePage);
    check('organize: Alt+arrow moves the focused page, and the focus follows it', JSON.stringify(moved) === '[2,1,3,4,5,6,7,8]' && focused === '1', `${moved} focus on ${focused}`);
    await page.keyboard.press('r');
    await page.waitForFunction(() => /rotate\(90deg\)/.test(document.querySelectorAll('#organize-pages [role="option"] img')[1].getAttribute('style')));
    await page.keyboard.press('End');
    await page.waitForFunction(() => document.activeElement?.querySelector('img')?.dataset.sourcePage === '8');
    await page.keyboard.press('Delete');
    await page.waitForFunction(() => document.querySelectorAll('#organize-pages [role="option"]').length === 7);
    check('organize: R turns the page and Delete removes one', JSON.stringify(await order()) === '[2,1,3,4,5,6,7]', JSON.stringify(await order()));

    await page.getByRole('button', { name: /^export$/i }).click();
    await page.getByText(/7 pages in handbook-organized\.pdf/).waitFor({ timeout: 30000 });
    const all = await readPdf(await saveDownload(/^handbook-organized\.pdf$/, () => page.getByRole('button', { name: /^download handbook-organized/i }).click()));
    check('organize export honours order, rotation and deletion', all.pages.length === 7 && /Working hours/.test(all.pages[0].text)
      && /Staff handbook/.test(all.pages[1].text) && all.pages[1].rotate === 90 && all.pages.filter(p => p.rotate !== 0).length === 1 && /Budget 2027/.test(all.pages[6].text),
      all.pages.map(p => `${p.text.split(' ').slice(0, 2).join(' ')}@${p.rotate}`).join(', '));
    check('organize export keeps the bookmarks', JSON.stringify(all.outline) === '["Appendix A","Appendix B"]', all.outline.join(', '));

    // The selection: click the third page, Shift+click the fifth; "Selected pages" exports those three, in order.
    await options.nth(2).click();
    await options.nth(4).click({ modifiers: ['Shift'] });
    await page.getByRole('radio', { name: /^Selected pages/ }).check();
    await page.getByRole('button', { name: /^export$/i }).click();
    await page.getByText(/3 pages in handbook-selection\.pdf/).waitFor({ timeout: 30000 });
    const selected = await readPdf(await saveDownload(/^handbook-selection\.pdf$/, () => page.getByRole('button', { name: /^download handbook-selection/i }).click()));
    check('organize exports exactly the selected pages', selected.pages.length === 3 && /Leave/.test(selected.pages[0].text) && /Appendix A/.test(selected.pages[2].text),
      selected.pages.map(p => p.text.split(' ').slice(0, 2).join(' ')).join(', '));

    // Split by ranges: a ZIP of two PDFs; a range past the end is refused before any export.
    await page.getByRole('radio', { name: /^Split into several/ }).check();
    await page.getByRole('radio', { name: 'By ranges' }).check();
    await page.getByLabel(/^Page ranges/).fill('1-9');
    check('organize explains a bad range', await page.getByText('There are only 7 pages.').isVisible() && await page.getByRole('button', { name: /^export$/i }).isDisabled());
    await page.getByLabel(/^Page ranges/).fill('1-3, 4-7');
    await page.getByRole('button', { name: /^export$/i }).click();
    await page.getByText(/2 PDFs in handbook-split\.zip/).waitFor({ timeout: 30000 });
    const zip = fs.readFileSync(await saveDownload(/^handbook-split\.zip$/, () => page.getByRole('button', { name: /^download handbook-split/i }).click()));
    check('organize split is a ZIP of the ranges', zip.subarray(0, 4).toString('latin1') === 'PK\x03\x04'
      && JSON.stringify(zipNames(zip)) === '["handbook-part-1.pdf","handbook-part-2.pdf"]', zipNames(zip).join(', '));
    await options.first().focus();
    await page.keyboard.press('r');
    check('organize: a change marks the export stale', await page.getByText(/export again/i).isVisible());
    const code = await page.locator('section[aria-labelledby="code-heading"] code').innerText();
    check('organize shows the PdfMerger calls for the pages', /PdfMerger\.Merge\(handbook/.test(code) && /PageSelection\.Parse/.test(code), code.split('\n').slice(0, 3).join(' '));

    await page.setViewportSize({ width: 390, height: 844 });
    await page.waitForTimeout(800);
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
    check('no horizontal overflow on mobile (organize)', overflow <= 0, overflow > 0 ? `${overflow}px too wide` : '');
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(500);
    await page.screenshot({ path: path.join(shots, 'organize-mobile.png'), fullPage: true });
    await page.setViewportSize({ width: 1440, height: 1000 });

    // Files added later go at the end and leave the arrangement alone; removing a file takes out its pages only.
    const arranged = await order();
    await page.getByRole('button', { name: /sample files/i }).first().click();
    await options.nth(14).waitFor({ timeout: 30000 });
    const appended = await order();
    check('organize: files added later go at the end, the arrangement stays',
      JSON.stringify(appended.slice(0, 7)) === JSON.stringify(arranged) && appended.slice(7).join() === '9,10,11,12,13,14,15,16', appended.join(','));
    await page.locator('#file-1-remove').click();
    const files = page.locator('ul[aria-label="Files"] > li');
    await page.waitForFunction(() => document.querySelectorAll('#organize-pages [role="option"]').length === 14, null, { timeout: 10000 });
    const left = await order();
    const names = await files.locator('span[title]').evaluateAll(spans => spans.map(span => span.title).join());
    check('organize: removing a file takes out its pages only',
      left.length === 14 && !left.includes(7) && !left.includes(8) && names === 'handbook.pdf,handbook.pdf,budget-2027.pdf', `${left.join(',')} · ${names}`);
  });

  // Installable and offline. A visitor's first visit installs the worker; the next one takes its boot files from the
  // cache; with the server gone, every route still starts; a new deploy is offered by the update toast, whose reload
  // swaps the cache; the kill switch removes the worker. A context of its own, so it starts with no worker and no cache.
  await step('offline', async () => {
    const offline = await browser.newContext({ viewport: { width: 1440, height: 1000 } });
    const errors = [];
    try {
      const p = await offline.newPage();
      p.on('pageerror', e => errors.push(`${p.url()}: ${e.message}`));
      const worker = () => p.evaluate(async () => {
        const registration = await navigator.serviceWorker.getRegistration();
        return { scope: registration?.scope ?? null, state: registration?.active?.state ?? null, controlled: !!navigator.serviceWorker.controller, caches: await caches.keys() };
      });
      await p.goto(`${base}/MoretusPDF/`);
      await booted(p);
      await p.waitForFunction(() => document.documentElement.dataset.offline === 'ready', null, { timeout: 60000 });
      // What the first visit loaded before the worker existed was handed over to it: fonts, modules, styles.
      const handedOver = await p.evaluate(async () => {
        const scope = (await navigator.serviceWorker.getRegistration()).scope;
        const urls = performance.getEntriesByType('resource').map(e => e.name).filter(u => u.startsWith(scope) && !u.endsWith('.html'));
        const missing = [];
        for (const url of urls) if (!(await caches.match(url))) missing.push(url);
        return { count: urls.length, missing };
      });
      check('the first visit\'s files are cached once the worker is ready', handedOver.count > 20 && handedOver.missing.length === 0,
        `${handedOver.count} files, missing: ${handedOver.missing.slice(0, 3).join(' ')}`);
      const installed = await worker();
      check('the service worker controls the page, scoped to the site', installed.scope === `${base}/MoretusPDF/` && installed.state === 'activated'
        && installed.controlled && installed.caches.length === 1, JSON.stringify(installed));

      // Installable: Chrome's own verdict, and the icons the manifest names, at their declared sizes.
      const cdp = await offline.newCDPSession(p);
      // Playwright's contexts are incognito-like, which Chrome reports as such: that one says nothing about the site.
      const installability = (await cdp.send('Page.getInstallabilityErrors')).installabilityErrors.map(e => e.errorId).filter(id => id !== 'in-incognito');
      const manifestErrors = (await cdp.send('Page.getAppManifest')).errors.map(e => e.message);
      // The app's identity is the site's own path, not the origin that other GitHub Pages sites share.
      const { appId } = await cdp.send('Page.getAppId');
      check('Chrome reports the site installable', installability.length === 0 && manifestErrors.length === 0 && appId === `${base}/MoretusPDF/`,
        [...installability, ...manifestErrors, appId].join(', '));
      const manifestUrl = await p.evaluate(() => document.querySelector('link[rel="manifest"]')?.href);
      const manifest = await (await offline.request.get(manifestUrl)).json();
      const icons = [];
      for (const icon of manifest.icons.filter(i => i.type === 'image/png')) {
        const png = await (await offline.request.get(new URL(icon.src, manifestUrl).href)).body();
        icons.push(`${icon.sizes}${icon.purpose ? ' ' + icon.purpose : ''}=${png.readUInt32BE(16)}x${png.readUInt32BE(20)}`);
      }
      check('the manifest starts and scopes the app at the site\'s path, with its icons', new URL(manifest.start_url, manifestUrl).href === `${base}/MoretusPDF/`
        && new URL(manifest.scope, manifestUrl).href === `${base}/MoretusPDF/` && manifest.display === 'standalone'
        && icons.every(i => i.split('=')[0].split(' ')[0] === i.split('=')[1]) && icons.some(i => i.startsWith('512x512 maskable')) && icons.some(i => i.startsWith('192x192')),
        icons.join(', '));

      // Merge once, online: its lazy assemblies are cached when first used, not at install. And a deep link, which the
      // server answers with 404.html and a 404 status: that answer must not be cached as the route's page.
      await p.goto(`${base}/MoretusPDF/merge`);
      await p.getByRole('button', { name: /sample files/i }).first().waitFor({ timeout: 60000 });
      await p.goto(`${base}/MoretusPDF/gallery/typography`);
      await p.locator('#sample-heading', { hasText: 'Typography' }).waitFor({ timeout: 60000 });
      pwa.hits = [];
      await p.goto(`${base}/MoretusPDF/`);
      await booted(p);
      // Every boot file named after its content comes from the cache. blazor.webassembly.js is the one _framework file
      // the SDK publishes without a content hash: like the page, it is fetched first, so the two always match.
      const framework = pwa.hits.filter(u => u.includes('/_framework/'));
      const hashed = framework.filter(u => /\.[0-9a-z]{10}\.(?:js|wasm|dat)(?:\.br)?$/.test(u));
      check('a repeat visit takes the boot files from the cache', pwa.hits.includes('/MoretusPDF/') && pwa.hits.includes('/MoretusPDF/_framework/blazor.webassembly.js')
        && hashed.length === 0 && framework.every(u => u.endsWith('/blazor.webassembly.js')),
        `${pwa.hits.length} requests to the server, ${hashed.length} for a hashed boot file; under _framework: ${framework.join(' ')}`);

      // The server is gone: every route, and a deep link GitHub Pages would answer with 404.html, starts from the cache;
      // so do a French and a Dutch page, though only English pages were visited (the worker caches every language).
      pwa.offline = true;
      for (const route of [...routes, 'gallery/typography', 'fr/', 'nl/invoice']) {
        const response = await p.goto(`${base}/MoretusPDF/${route}`);
        const html = await response.text();
        if (route === 'gallery/typography') await p.locator('#sample-heading', { hasText: 'Typography' }).waitFor({ timeout: 60000 });
        else await booted(p);
        const h1 = (await p.locator('h1').first().innerText()).trim();
        const expected = route === 'gallery/typography' ? staticHead.gallery?.h1 : (staticHead[route] ?? languageHead[route])?.h1;
        check(`offline: /${route} starts from the cache`, response.status() === 200 && response.fromServiceWorker() && !html.includes('noindex') && h1 === expected,
          `${response.status()} ${response.fromServiceWorker() ? 'from the worker' : 'from the network'}, h1 ${h1}`);
      }
      // An unknown French path: the French start page, which the app routes (to its "page not found", in French).
      {
        const response = await p.goto(`${base}/MoretusPDF/fr/zzz`);
        const html = await response.text();
        await booted(p);
        const lang = await p.evaluate(() => document.documentElement.lang);
        check('offline: an unknown /fr/ path falls back to the French start page', response.status() === 200 && response.fromServiceWorker()
          && /<html lang="fr">/.test(html) && html.includes(`${siteUrl}fr/"`) && lang === 'fr', `${response.status()} lang ${lang}, h1 ${(await p.locator('h1').first().innerText()).trim()}`);
      }
      pwa.offline = false;

      // A new deploy: the toast offers it, and its reload activates it and drops the previous build's cache.
      await p.goto(`${base}/MoretusPDF/invoice`);
      await booted(p);
      const before = (await worker()).caches;
      pwa.worker = text => text.replace(/("version":\s*")([^"]+)/, '$1$2-next') + '\n/* the next deploy */\n';
      await p.evaluate(() => navigator.serviceWorker.getRegistration().then(r => r.update()));
      const toast = p.locator('#update-toast');
      await toast.waitFor({ state: 'visible', timeout: 30000 });
      check('a new deploy shows the update toast', await toast.getByRole('button', { name: 'Reload' }).isVisible(), (await toast.innerText()).replace(/\s+/g, ' '));
      await Promise.all([p.waitForEvent('load', { timeout: 30000 }), toast.getByRole('button', { name: 'Reload' }).click()]);
      await booted(p);
      const after = await worker();
      check('the reload activates the new version and removes the old cache', after.controlled && after.caches.length === 1 && after.caches[0] === `${before[0]}-next`,
        `${before.join(' ')} -> ${after.caches.join(' ')}`);

      // The kill switch: the deployed worker deletes the caches and unregisters itself.
      pwa.worker = text => text.replace('const killSwitch = false;', 'const killSwitch = true;') + '\n/* the kill switch */\n';
      await p.evaluate(() => navigator.serviceWorker.getRegistration().then(r => r.update()));
      await p.waitForFunction(async () => !(await navigator.serviceWorker.getRegistration()) && (await caches.keys()).length === 0, null, { timeout: 30000 });
      check('the kill switch removes the worker and its caches', true);
      pwa.worker = null;
      check('no page error while offline or updating', errors.length === 0, errors.slice(0, 3).join(' | '));
    } finally {
      pwa.offline = false;
      pwa.worker = null;
      await offline.close();
    }
  });

  check('no console errors', consoleErrors.length === 0, consoleErrors.slice(0, 5).join(' | '));
  check('no missing asset (404 other than the deep-link document)', missing.length === 0, missing.slice(0, 5).join(' | '));
  check('no request leaves the site', external.length === 0, external.slice(0, 5).join(' | '));
  await browser.close();
  server.close();
  const failed = results.filter(r => !r.ok).length;
  console.log(`RESULT ${results.length - failed}/${results.length} passed`);
  process.exit(failed ? 1 : 0);
})();
