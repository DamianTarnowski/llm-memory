import { createRequire } from 'node:module';
import { join } from 'node:path';
import { kombajnBaseUrl } from './kombajn-fixture.mjs';

const requireFromSuite = createRequire(`${process.cwd()}/`);
const { defineConfig } = requireFromSuite('@playwright/test');

const { KOMBAJN_OUTPUT_DIR, KOMBAJN_RUN_ID } = process.env;
if (!KOMBAJN_OUTPUT_DIR || !KOMBAJN_RUN_ID) {
  throw new Error('Run this suite through Kombajn.');
}

export default defineConfig({
  testDir: '.',
  testMatch: ['smoke.spec.mjs'],
  outputDir: join(KOMBAJN_OUTPUT_DIR, 'artifacts'),
  metadata: { kombajnRunId: KOMBAJN_RUN_ID },
  projects: [{ name: 'http' }],
  reporter: [['json', { outputFile: join(KOMBAJN_OUTPUT_DIR, 'results.json') }]],
  use: { baseURL: kombajnBaseUrl() },
});
