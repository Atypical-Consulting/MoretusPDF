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
  if (!file.startsWith(root) || !fs.existsSync(file) || fs.statSync(file).isDirectory()) {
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
  const context = await browser.newContext({ viewport: { width: 1440, height: 1000 }, acceptDownloads: true });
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
  const settle = () => page.waitForTimeout(600);
  const step = async (name, fn) => { try { await fn(); } catch (e) { check(name, false, e.message.split('\n')[0]); } };

  // Home
  await step('home loads', async () => {
    await page.goto(`${base}/MoretusPDF/`);
    await page.getByRole('heading', { level: 1 }).first().waitFor({ timeout: 60000 });
    await settle();
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(300); await page.screenshot({ path: path.join(shots, 'home.png'), fullPage: true });
    check('home loads', true, await page.getByRole('heading', { level: 1 }).first().innerText());
  });

  // Invoice via deep link (served by 404.html, like GitHub Pages)
  await step('invoice deep link + generate + download', async () => {
    const t0 = Date.now();
    await page.goto(`${base}/MoretusPDF/invoice`);
    await page.getByRole('button', { name: /load sample/i }).first().waitFor({ timeout: 60000 });
    check('invoice deep link reload boots the app', true, `${Date.now() - t0} ms to interactive`);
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

  // Merge with the sample files (one is damaged)
  await step('merge', async () => {
    await page.goto(`${base}/MoretusPDF/merge`);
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

  // Gallery: open a sample through its deep link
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
  });

  // Mobile layout
  await step('mobile', async () => {
    await page.setViewportSize({ width: 390, height: 844 });
    await page.goto(`${base}/MoretusPDF/invoice`);
    await page.getByRole('button', { name: /load sample/i }).first().waitFor({ timeout: 60000 });
    await page.waitForTimeout(1500);
    await page.evaluate(() => window.scrollTo(0, 0)); await page.waitForTimeout(300); await page.screenshot({ path: path.join(shots, 'invoice-mobile.png'), fullPage: false });
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth);
    check('no horizontal overflow on mobile', !overflow);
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
