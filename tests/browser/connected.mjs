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
  await page.getByRole('link', { name: 'Search', exact: true }).click();
  await page.getByRole('searchbox', { name: 'Search query' }).fill('night ferry');
  await page.getByLabel('Full text only').check();
  await page.getByRole('button', { name: 'Decision', exact: true }).click();
  const budget = page.getByLabel('Estimated token budget');
  await budget.fill('32');
  const search = page.getByRole('button', { name: 'Search', exact: true });
  await search.click();
  await expect(page.getByText('No complete note fits the estimated token budget.')).toBeVisible();
  await expect(page.locator('.note')).toHaveCount(0);
  await budget.fill('1000');
  await search.click();
  await expect(page.locator('.note')).toHaveCount(1);
  await expect(page.locator('.note')).toContainText('Pier 12');
  await page.getByText('How the scores combined').click();
  await expect(page.locator('.contribution')).toHaveCount(1);
  await expect(page.locator('.contribution')).toContainText('1 / (60 + 1) = 0.016393');
  await page.getByRole('button', { name: 'Clear filters' }).click();
  await expect(page.getByLabel('Full text only')).toBeChecked();
  await expect(page.locator('.note')).toHaveCount(0);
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
  console.log('Published browser client verified full-text search, evidence, mode persistence and sign-out.');
} finally {
  await browser.close();
}
