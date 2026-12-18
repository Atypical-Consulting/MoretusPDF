// Drives the PUBLISHED MoretusPDF Studio under /MoretusPDF/ with a GitHub-Pages-like server
// (unknown paths serve 404.html). Usage: node verify.js <site-root-containing-MoretusPDF> <screenshot-dir>
const http = require('http');
const fs = require('fs');
const path = require('path');
const { chromium } = require('playwright');

const root = path.resolve(process.argv[2]);
const shots = path.resolve(process.argv[3]);
fs.mkdirSync(shots, { recursive: true });
const types = { '.html': 'text/html', '.js': 'text/javascript', '.mjs': 'text/javascript', '.css': 'text/css', '.json': 'application/json',
  '.wasm': 'application/wasm', '.svg': 'image/svg+xml', '.png': 'image/png', '.ttf': 'font/ttf', '.otf': 'font/otf', '.woff2': 'font/woff2',
  '.dat': 'application/octet-stream', '.dll': 'application/octet-stream', '.pdb': 'application/octet-stream', '.txt': 'text/plain', '.md': 'text/plain', '.ico': 'image/x-icon' };

const server = http.createServer((req, res) => {
  const url = decodeURIComponent(req.url.split('?')[0]);
  let file = path.join(root, url);
  if (url.endsWith('/')) file = path.join(file, 'index.html');
  const rel = path.relative(root, file); // "/../<root>-sibling/x" passes a startsWith(root) test
  if (rel === '..' || rel.startsWith('..' + path.sep) || path.isAbsolute(rel) || !fs.existsSync(file) || fs.statSync(file).isDirectory()) {
    res.writeHead(404, { 'content-type': 'text/html' });
    return res.end(fs.readFileSync(path.join(root, 'MoretusPDF', '404.html')));
  }
  res.writeHead(200, { 'content-type': types[path.extname(file)] || 'application/octet-stream' });
  fs.createReadStream(file).pipe(res);
});

const results = [];
const check = (name, ok, detail = '') => { results.push({ name, ok, detail }); console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail ? ' — ' + detail : ''}`); };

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
  const settle = () => page.waitForTimeout(600);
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

  // Home
  await step('home loads', async () => {
    await page.goto(`${base}/MoretusPDF/`);
    await page.getByRole('heading', { level: 1 }).first().waitFor({ timeout: 60000 });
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

  // Invoice via deep link (served by 404.html, like GitHub Pages)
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
  });

  // Gallery: the overview, a sample deep link, then every sample in turn through the sample list
  await step('gallery', async () => {
    await page.goto(`${base}/MoretusPDF/gallery`);
    await page.getByRole('heading', { level: 1 }).first().waitFor({ timeout: 60000 });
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
    let previous = await page.locator('[data-testid="generation-stats"] code').first().getAttribute('title');
    for (let i = 0; i < count; i++) {
      const link = samples.nth(i);
      const title = (await link.locator('span').first().innerText()).trim();
      await link.click();
      await page.locator('#sample-heading', { hasText: title }).waitFor({ timeout: 30000 });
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
  });

  // Mobile layout
  await step('mobile', async () => {
    await page.setViewportSize({ width: 390, height: 844 });
    // Home: the hero's code sample is wider than a phone; it must scroll inside its block, not widen the page.
    await page.goto(`${base}/MoretusPDF/`);
    await page.getByRole('heading', { level: 1 }).first().waitFor({ timeout: 60000 });
    await page.waitForTimeout(600);
    const homeOverflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
    check('no horizontal overflow on mobile (home)', homeOverflow <= 0, homeOverflow > 0 ? `${homeOverflow}px too wide` : '');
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
    const failing = await browser.newContext({ viewport: { width: 1440, height: 1000 } });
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

  // Merge, reached through the menu (in-app navigation): the router fetches PdfPig first.
  await step('merge', async () => {
    await page.goto(`${base}/MoretusPDF/`);
    await page.getByRole('heading', { level: 1 }).first().waitFor({ timeout: 60000 });
    await page.getByRole('link', { name: 'Merge', exact: true }).first().click();
    await page.getByRole('button', { name: /sample files/i }).first().waitFor({ timeout: 60000 });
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
    check('merge download is a PDF', fs.readFileSync(file).subarray(0, 5).toString() === '%PDF-', download.suggestedFilename());
  });

  check('PdfPig and CodePages are fetched for /merge', lazy.some(f => /^UglyToad\.PdfPig\./.test(f)) && lazy.some(f => /^System\.Text\.Encoding\.CodePages/.test(f)), [...new Set(lazy)].join(', '));

  // Merge through a deep link (a reload served by 404.html): the router loads PdfPig on the first navigation too.
  await step('merge deep link reload', async () => {
    await page.goto(`${base}/MoretusPDF/merge`);
    await page.getByRole('button', { name: /sample files/i }).first().waitFor({ timeout: 60000 });
    await page.getByRole('button', { name: /sample files/i }).first().click();
    await page.getByRole('button', { name: /^merge/i }).first().click();
    await page.getByText(/same input/i).first().waitFor({ timeout: 30000 });
    check('merge deep link reload boots the app and merges', (await page.getByText(/skipped/i).count()) > 0);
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
