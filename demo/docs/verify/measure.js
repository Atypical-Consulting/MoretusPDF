// Measures the cold load of the PUBLISHED MoretusPDF Studio under /MoretusPDF/, the way GitHub Pages
// serves it: gzip negotiated on the fly for text and wasm, no Brotli negotiation, 404.html for unknown paths.
// Usage: node measure.js <site-root-containing-MoretusPDF> [runs=3] [profile=fast4g|none] [path=""]
// "path" is the page to load under /MoretusPDF/: "" (the default) is the home page, "fr/" the French home page.
//
// Every run is a fresh browser context (an empty but enabled HTTP cache, as for a first visit, and empty
// Cache Storage), with the network
// throttled through the Chrome DevTools Protocol. "fast4g" is Chrome DevTools' "Fast 4G" preset:
// 9 Mbps down and 1.5 Mbps up, each multiplied by 0.9, and 60 ms RTT multiplied by 2.75 (165 ms).
// Reported per run, then as the median:
//   - shell:    first-contentful-paint, the first thing the visitor sees;
//   - ready:    the home <h1> is rendered by Blazor and the "Run this code" button is enabled (found by its English
//               text, or else as the primary button of the code panel, so a translated home page is measured too);
//   - critical: bytes transferred (compressed) and decoded before "ready";
//   - pdfpig:   whether any PdfPig or CodePages assembly was requested before "ready";
//   - markdig:  whether the Markdown parser (lazy-loaded by /markdown-to-pdf only) was requested before "ready";
//   - fr / nl:  whether a French or Dutch satellite assembly (a _framework/fr/ or _framework/nl/ path) was requested
//               before "ready";
//   - resources: whether any satellite assembly (a *.resources.* file, whatever its culture) was requested before "ready";
//   - localization: whether the Microsoft.Extensions.Localization assemblies were requested before "ready".
const http = require('http');
const fs = require('fs');
const path = require('path');
const zlib = require('zlib');
const { chromium } = require('playwright');

const root = path.resolve(process.argv[2]);
const runs = Number(process.argv[3] || 3);
const profile = process.argv[4] || 'fast4g';
const pagePath = (process.argv[5] || '').replace(/^\/+/, '');
const profiles = {
  fast4g: { offline: false, latency: 60 * 2.75, downloadThroughput: (9 * 1000 * 1000 / 8) * 0.9, uploadThroughput: (1.5 * 1000 * 1000 / 8) * 0.9 },
  none: null,
};
const types = { '.html': 'text/html', '.js': 'text/javascript', '.mjs': 'text/javascript', '.css': 'text/css', '.json': 'application/json',
  '.wasm': 'application/wasm', '.svg': 'image/svg+xml', '.png': 'image/png', '.ttf': 'font/ttf', '.otf': 'font/otf', '.woff2': 'font/woff2',
  '.dat': 'application/octet-stream', '.txt': 'text/plain', '.ico': 'image/x-icon' };
// GitHub Pages compresses these on the fly (measured on the live site); fonts and images go as they are.
const compressible = new Set(['.html', '.js', '.mjs', '.css', '.json', '.wasm', '.svg', '.dat', '.txt', '.ttf', '.otf']);
const gzipCache = new Map();

const server = http.createServer((req, res) => {
  const url = decodeURIComponent(req.url.split('?')[0]);
  let file = path.join(root, url);
  if (url.endsWith('/')) file = path.join(file, 'index.html');
  let status = 200;
  const rel = path.relative(root, file); // "/../<root>-sibling/x" passes a startsWith(root) test
  if (rel === '..' || rel.startsWith('..' + path.sep) || path.isAbsolute(rel) || !fs.existsSync(file) || fs.statSync(file).isDirectory()) {
    status = 404;
    file = path.join(root, 'MoretusPDF', '404.html');
  }
  const ext = path.extname(file);
  const headers = { 'content-type': types[ext] || 'application/octet-stream', 'cache-control': 'max-age=600' };
  let body = fs.readFileSync(file);
  if (compressible.has(ext) && /\bgzip\b/.test(req.headers['accept-encoding'] || '')) {
    if (!gzipCache.has(file)) gzipCache.set(file, zlib.gzipSync(body, { level: 6 }));
    body = gzipCache.get(file);
    headers['content-encoding'] = 'gzip';
  }
  headers['content-length'] = body.length;
  res.writeHead(status, headers);
  res.end(body);
});

const median = xs => { const s = [...xs].sort((a, b) => a - b); return s[Math.floor(s.length / 2)]; };
const kb = n => `${(n / 1024).toFixed(0)} KB`;

(async () => {
  await new Promise(r => server.listen(0, r));
  const base = `http://127.0.0.1:${server.address().port}`;
  const browser = await chromium.launch({ channel: 'chromium' });
  const rows = [];
  for (let i = 0; i < runs; i++) {
    const context = await browser.newContext({ viewport: { width: 1440, height: 1000 } });
    const page = await context.newPage();
    const cdp = await context.newCDPSession(page);
    await cdp.send('Network.enable');
    if (profiles[profile]) await cdp.send('Network.emulateNetworkConditions', profiles[profile]);
    const requests = new Map();
    let ready = false;
    let transferredBeforeReady = 0, decodedBeforeReady = 0, pdfpigBeforeReady = false, markdigBeforeReady = false, countBeforeReady = 0;
    let frBeforeReady = false, nlBeforeReady = false, resourcesBeforeReady = false, localizationBeforeReady = false;
    cdp.on('Network.requestWillBeSent', e => {
      requests.set(e.requestId, e.request.url);
      if (!ready && /PdfPig|CodePages/i.test(e.request.url)) pdfpigBeforeReady = true;
      if (!ready && /Markdig/i.test(e.request.url)) markdigBeforeReady = true;
      if (!ready && /\/_framework\/fr\//.test(e.request.url)) frBeforeReady = true;
      if (!ready && /\/_framework\/nl\//.test(e.request.url)) nlBeforeReady = true;
      if (!ready && /\.resources\./i.test(e.request.url)) resourcesBeforeReady = true;
      if (!ready && /Microsoft\.Extensions\.Localization/i.test(e.request.url)) localizationBeforeReady = true;
    });
    const decoded = new Map();
    cdp.on('Network.dataReceived', e => decoded.set(e.requestId, (decoded.get(e.requestId) || 0) + e.dataLength));
    cdp.on('Network.loadingFinished', e => {
      if (ready) return;
      transferredBeforeReady += e.encodedDataLength;
      decodedBeforeReady += decoded.get(e.requestId) || 0;
      countBeforeReady++;
    });

    await page.goto(`${base}/MoretusPDF/${pagePath}`, { waitUntil: 'commit' });
    const readyAt = await page.waitForFunction(() => {
      const h1 = document.querySelector('main h1, h1');
      const run = [...document.querySelectorAll('button')].find(b => /run this code/i.test(b.textContent || ''))
        || document.querySelector('main button.btn-primary.btn-sm');
      return h1 && run && !run.disabled && !run.hasAttribute('aria-disabled') ? performance.now() : 0;
    }, null, { timeout: 300000, polling: 50 }).then(h => h.jsonValue());
    ready = true;
    const fcp = await page.evaluate(() => (performance.getEntriesByName('first-contentful-paint')[0] || {}).startTime || 0);
    rows.push({ fcp, readyAt, transferred: transferredBeforeReady, decoded: decodedBeforeReady, requests: countBeforeReady, pdfpig: pdfpigBeforeReady, markdig: markdigBeforeReady,
      fr: frBeforeReady, nl: nlBeforeReady, resources: resourcesBeforeReady, localization: localizationBeforeReady });
    console.log(`run ${i + 1}: shell ${fcp.toFixed(0)} ms, ready ${readyAt.toFixed(0)} ms, ${countBeforeReady} requests, ${kb(transferredBeforeReady)} transferred, ${kb(decodedBeforeReady)} decoded, PdfPig before ready: ${pdfpigBeforeReady}, Markdig before ready: ${markdigBeforeReady}, `
      + `fr satellite before ready: ${frBeforeReady}, nl satellite before ready: ${nlBeforeReady}, `
      + `resources before ready: ${resourcesBeforeReady}, Localization before ready: ${localizationBeforeReady}`);
    await context.close();
  }
  await browser.close();
  server.close();
  console.log(`MEDIAN (${profile}, ${runs} runs${pagePath ? `, /MoretusPDF/${pagePath}` : ''}): shell ${median(rows.map(r => r.fcp)).toFixed(0)} ms | ready ${median(rows.map(r => r.readyAt)).toFixed(0)} ms | `
    + `${median(rows.map(r => r.requests))} requests | ${kb(median(rows.map(r => r.transferred)))} transferred | ${kb(median(rows.map(r => r.decoded)))} decoded | `
    + `PdfPig before ready: ${rows.some(r => r.pdfpig)} | Markdig before ready: ${rows.some(r => r.markdig)} | `
    + `fr satellite before ready: ${rows.some(r => r.fr)} | nl satellite before ready: ${rows.some(r => r.nl)} | `
    + `resources before ready: ${rows.some(r => r.resources)} | Localization before ready: ${rows.some(r => r.localization)}`);
})();
