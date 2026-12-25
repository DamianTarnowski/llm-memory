import { defineConfig } from '@playwright/test';

const url = 'http://127.0.0.1:29761';
export default defineConfig({
  workers: 1,
  timeout: 60_000,
  expect: { timeout: 15_000 },
  outputDir: 'artifacts',
  webServer: {
    command: 'dotnet run --project ../../src/Memory.Web -c Release --no-build --no-launch-profile --urls ' + url,
    url, timeout: 90_000, reuseExistingServer: false
  },
  use: { baseURL: url },
  projects: [
    { name: 'desktop', use: { viewport: { width: 1280, height: 840 } } },
    { name: 'phone', testMatch: ['**/demo.spec.mjs', '**/ranking.spec.mjs'], use: { viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true } }
  ]
});
