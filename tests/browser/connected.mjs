// Invoked by the disposable database round trip. Only the ephemeral project key enters this browser.
import { chromium, expect } from '@playwright/test';

const origin = process.env.MEMORY_WEB_ORIGIN;
const key = process.env.MEMORY_DISPOSABLE_KEY;
if (!key || !origin || new URL(origin).hostname !== '127.0.0.1') {
  throw new Error('Use scripts/qa/roundtrip.py with MEMORY_BROWSER_ROOT.');
}

const browser = await chromium.launch();
try {
  const page = await browser.newPage({ baseURL: origin, viewport: { width: 1240, height: 900 } });
  page.setDefaultTimeout(20000);
  const errors = [];
  page.on('pageerror', e => errors.push(e.name));
  await page.goto('/');
  await expect(page.getByText('Quote verified')).toBeVisible({ timeout: 25000 });
  await page.getByRole('link', { name: 'Connect to API' }).click();
  await page.locator('input[type="password"]').fill(key);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await expect(page.getByRole('heading', { name: 'LLM Memory', exact: true })).toBeVisible();
  await expect(page.getByText('Connected to', { exact: false })).toBeVisible();
  await page.getByRole('link', { name: 'Evidence', exact: true }).click();
  await page.getByLabel('Search terms').fill('night ferry');
  await page.getByLabel('Bytes').fill('320');
  await page.getByRole('button', { name: 'Recall' }).click();
  await expect(page.getByText('Pier 4 is for freight only.', { exact: false })).toBeVisible();
  await page.getByRole('button', { name: 'Verify quote' }).click();
  await expect(page.getByText('Verified at last check')).toBeVisible();
  await page.getByRole('button', { name: 'Read source' }).click();
  await expect(page.locator('mark')).toContainText('Pier 12');
  await page.getByRole('link', { name: 'Skill changes' }).click();
  const suggest = page.getByRole('button', { name: 'Suggest', exact: true });
  const auto = page.getByRole('button', { name: 'AutoExecute' });
  await expect(auto).toHaveAttribute('aria-pressed', 'true');
  await suggest.click();
  await expect(suggest).toHaveAttribute('aria-pressed', 'true');
  await page.reload();
  await expect(suggest).toHaveAttribute('aria-pressed', 'true');
  await auto.click();
  await expect(auto).toHaveAttribute('aria-pressed', 'true');
  await page.getByRole('link', { name: 'Account' }).click();
  await page.getByRole('button', { name: /Sign out/ }).click();
  await expect(page.getByText('Quote verified')).toBeVisible();
  expect(errors).toEqual([]);
  console.log('Published browser client verified live evidence, mode persistence and sign-out.');
} finally {
  await browser.close();
}
