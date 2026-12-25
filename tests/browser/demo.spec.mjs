import { test, expect } from '@playwright/test';

test('inspect a correction offline and verify the serialized byte budget', async ({ page }, info) => {
  const errors = [];
  const outbound = [];
  page.on('pageerror', e => errors.push(e.message));
  page.on('request', request => {
    const url = new URL(request.url());
    if (url.protocol.startsWith('http') && url.origin !== info.project.use.baseURL)
      outbound.push(url.origin);
  });

  await page.goto('/');
  await expect(page.getByRole('heading', { name: /Where does the.*night ferry board/ })).toBeVisible();
  await expect(page).toHaveURL(/\/demo$/);
  const output = page.locator('.result p');
  await expect(output).toContainText('Pier 12');
  await expect(page.getByText('Quote verified')).toBeVisible();
  await expect(page.getByText('Superseded')).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
  await page.screenshot({ path: 'artifacts/demo-' + info.project.name + '.png', fullPage: true });

  await page.getByRole('button', { name: /Original/ }).click();
  await expect(output).toHaveText('The night ferry boards at Pier 4.');
  await expect(page.getByText('Superseded')).toHaveCount(0);
  await page.getByRole('button', { name: /Correction/ }).click();
  await page.getByText('Inspect the JSON payload').click();
  await page.getByText('Read the full active note').click();
  const budget = page.getByRole('slider');
  for (const [key, bytes] of [['Home', 256], ['End', 1024]]) {
    await budget.press(key);
    await expect(budget).toHaveValue(String(bytes));
    await expect(page.locator('output')).toContainText('/ ' + bytes + ' bytes');
    const wire = await page.locator('pre').textContent();
    const item = JSON.parse(wire).items[0];
    expect(Buffer.byteLength(wire)).toBeLessThanOrEqual(bytes);
    expect(item.text).toContain('Pier 12');
    expect(item.partial).toBe(bytes === 256);
    expect((await page.locator('.full').textContent()).slice(item.start, item.end)).toBe(item.text);
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
  }
  expect(outbound).toEqual([]);
  expect(errors).toEqual([]);
});
