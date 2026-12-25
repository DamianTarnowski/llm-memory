import { test, expect } from '@playwright/test';
import { mkdir, readFile, writeFile } from 'node:fs/promises';
import { join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

// v2.0.0 shipped with CRLF in the two embedded assets and LF in the HTML shell.
// Normalize only the assets. The captured source text and evidence must stay verbatim.
const embeddedText = text => text.replace(/\r\n?|\n/g, '\r\n');

// A tiny, standalone replay of the actual C# results. Only the two fictional
// notices on /demo are captured. No API connection or client storage is used.
test('export and verify all 98 states of the standalone harbor example', async ({ page, browser }) => {
  test.setTimeout(120000);
  await page.goto('/demo');
  await expect(page.getByText('Quote verified')).toBeVisible();
  const repo = 'https://github.com/DamianTarnowski/llm-memory';
  const revisions = [];
  const templates = [];
  for (const index of [0, 1]) {
    await page.locator('.versions button').nth(index).click();
    await expect(page.locator('.result p')).toContainText(index ? 'Pier 12' : 'Pier 4');
    const source = await page.locator('.full').textContent();
    const packets = {};
    for (let budget = 256; budget <= 1024; budget += 16) {
      await page.locator('#bytes').fill(String(budget));
      await expect(page.locator('output')).toHaveText(new RegExp('/ ' + budget + ' bytes$'));
      const wire = await page.locator('pre').textContent();
      const quote = JSON.parse(wire).items[0];
      expect(Buffer.byteLength(wire)).toBeLessThanOrEqual(budget);
      expect(source.slice(quote.start, quote.end)).toBe(quote.text);
      packets[budget] = wire;
    }
    revisions.push({ source, packets });
    templates.push(await page.locator('.lab').evaluate((lab, repoUrl) => {
      const copy = lab.cloneNode(true);
      for (const element of copy.querySelectorAll('*')) {
        for (const name of element.getAttributeNames()) {
          if (/^b-[a-z0-9]+$|^_bl_|^on/i.test(name)) element.removeAttribute(name);
        }
      }
      copy.querySelector('.brand').href = repoUrl;
      // The offline replay has no Blazor router. Omit the live-only link
      // together with its indentation, preserving the original footer bytes.
      const rankingLink = copy.querySelector('.ranking-link');
      const indent = rankingLink.previousSibling;
      if (indent?.nodeType === Node.TEXT_NODE && !indent.textContent.trim()) indent.remove();
      rankingLink.remove();
      const link = copy.querySelector('.connect');
      link.textContent = 'Server setup';
      link.href = repoUrl + '/blob/master/docs/GETTING-STARTED.md';
      copy.querySelector('footer span').textContent = 'Offline replay · Two fictional notes · 98 results from the C# example';
      return copy.outerHTML.replace(/<!--[\s\S]*?-->/g, '');
    }, repo));
  }

  const dir = fileURLToPath(new URL('.', import.meta.url));
  const css = await readFile(join(dir, '../../src/Memory.Web/Pages/Demo.razor.css'), 'utf8');
  const js = await readFile(join(dir, 'replay.js'), 'utf8');
  const data = JSON.stringify(revisions).replaceAll('<', '\\u003c');
  const render = (styles, script) => `<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
  <title>LLM Memory · The night ferry</title>
  <style>
    * { box-sizing: border-box }
    body, h1, h2, p { margin: 0 }
    button, input { font: inherit }
    button, summary { cursor: pointer }
    svg { vertical-align: middle }
    ${embeddedText(styles)}
  </style>
</head>
<body>
  <div id="view"></div>
  <noscript>Enable JavaScript to replay the two local notices. This file makes no network requests.</noscript>
  <template id="original">${templates[0]}</template>
  <template id="correction">${templates[1]}</template>
  <script type="application/json" id="revisions">${data}</script>
  <script>${embeddedText(script)}</script>
</body>
</html>
`;
  const html = render(css, js);
  const lf = text => text.replace(/\r\n?/g, '\n');
  const crlf = text => lf(text).replaceAll('\n', '\r\n');
  expect(render(lf(css), lf(js))).toBe(html);
  expect(render(crlf(css), crlf(js))).toBe(html);
  const target = resolve('artifacts/llm-memory-demo.html');
  const referencePath = process.env.MEMORY_DEMO_REFERENCE;
  const reference = referencePath ? await readFile(resolve(referencePath)) : null;
  await mkdir('artifacts', { recursive: true });
  await writeFile(target, html);
  if (reference) {
    expect((await readFile(target)).equals(reference), 'export matches the supplied release file byte for byte').toBe(true);
  }

  const local = await browser.newContext({ offline: true, viewport: { width: 1280, height: 840 } });
  try {
    const replay = await local.newPage();
    const errors = [];
    replay.on('pageerror', e => errors.push(e.message));
    replay.on('request', r => { if (!r.url().startsWith('file:')) errors.push(r.url()); });
    await replay.goto(pathToFileURL(target).href);
    await expect(replay.locator('output')).toHaveText('275 / 320 bytes');
    await replay.screenshot({ path: 'artifacts/replay.png', fullPage: true });
    for (const index of [0, 1]) {
      await replay.locator('.versions button').nth(index).click();
      for (const [budget, wire] of Object.entries(revisions[index].packets)) {
        await replay.locator('#bytes').fill(budget);
        expect(await replay.locator('pre').textContent()).toBe(wire);
        expect(await replay.locator('mark').textContent()).toBe(JSON.parse(wire).items[0].text);
        expect(await replay.locator('.full').textContent()).toBe(revisions[index].source);
      }
    }
    await replay.setViewportSize({ width: 390, height: 844 });
    expect(await replay.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
    expect(errors).toEqual([]);
  } finally { await local.close(); }
});
