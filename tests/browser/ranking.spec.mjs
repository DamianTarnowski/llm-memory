import { test, expect } from '@playwright/test';

test('a change in weight breaks the three-way tie without a provider', async ({ page }, info) => {
  const unexpected = [];
  page.on('pageerror', error => unexpected.push(error.name));
  page.on('request', request => {
    const url = new URL(request.url());
    if (url.protocol.startsWith('http') &&
        (url.origin !== info.project.use.baseURL || url.pathname.startsWith('/api/')))
      unexpected.push(url.pathname);
  });

  await page.goto('/demo');
  await page.getByRole('link', { name: 'Try the ranking lab' }).click();
  await expect(page).toHaveURL(/\/ranking$/);
  const rows = page.locator('li[data-note]');
  const winner = rows.first().locator('h3');
  const status = page.locator('.verdict');
  await expect(winner).toHaveText('Collection desk');
  await expect(rows.first().locator('.score')).toHaveText((2 / 62).toFixed(6));
  await page.screenshot({ path: 'artifacts/ranking-' + info.project.name + '.png', fullPage: true });

  await page.getByRole('button', { name: 'Show the tie' }).click();
  await expect(status).toContainText('3 notes tie for first');
  await expect(status).toBeFocused();
  await expect(rows.locator('h3')).toHaveText(['Rental terms', 'Collection desk', 'Trail map']);
  const weight = page.getByRole('slider', { name: /Full text weight/ });
  await weight.press('End');
  await expect(weight).toHaveAttribute('aria-valuetext', '2');
  await expect(winner).toHaveText('Trail map');
  await expect(rows.first().locator('.score')).toHaveText((2 / 61).toFixed(6));
  await weight.press('Home');
  await expect(winner).toHaveText('Rental terms');
  await expect(weight).toHaveAttribute('aria-valuetext', '0.25');

  await page.getByRole('checkbox', { name: 'Full text' }).uncheck();
  await expect(weight).toBeDisabled();
  await page.getByRole('checkbox', { name: 'Text vector' }).uncheck();
  await expect(status).toContainText('Choose at least one source');
  await expect(rows).toHaveCount(0);
  await page.getByRole('button', { name: 'Reset example' }).click();
  await expect(winner).toHaveText('Collection desk');
  await expect(weight).toHaveAttribute('aria-valuetext', '1');
  await expect(page.getByRole('slider', { name: /Collection desk rank/ })).toHaveValue('2');
  for (const width of [320, 390, 860, 1440]) {
    await page.setViewportSize({ width, height: 900 });
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
  }
  expect(unexpected).toEqual([]);
});
