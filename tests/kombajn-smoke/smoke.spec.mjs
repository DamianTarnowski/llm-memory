import { test, expect } from './kombajn-fixture.mjs';

test('root, OpenAPI and Kombajn health endpoints respond cleanly', async ({ request }) => {
  const root = await request.get('/');
  expect(root.status()).toBe(200);
  const rootJson = await root.json();
  expect(rootJson.service).toBe('Memory.Api');
  expect(rootJson.mcp).toBe('/mcp');
  expect(rootJson.recall).toBe('/api/recall');
  expect(rootJson.verifyQuote).toBe('/api/recall/verify');
  expect(rootJson.hygiene).toBe('/api/hygiene');
  expect(rootJson.importNotes).toBe('/api/notes/import');

  const kombajnHealth = await request.get('/kombajn/health');
  expect(kombajnHealth.status()).toBe(200);

  const openapi = await request.get('/openapi/v1.json');
  expect(openapi.status()).toBe(200);
  const schema = await openapi.json();
  expect(schema.paths['/api/recall'].post).toBeDefined();
  expect(schema.paths['/api/recall/verify'].post).toBeDefined();
});

test('fail-closed auth rejects invalid bearer key and admin-only secrets endpoint', async ({ request }) => {
  const badHeaders = { Authorization: 'Bearer mem_invalid_key_for_kombajn_qa' };
  const badBearer = await request.get('/api/notes', { headers: badHeaders });
  expect(badBearer.status()).toBe(401);

  const badHygiene = await request.get('/api/hygiene', { headers: badHeaders });
  expect(badHygiene.status()).toBe(401);

  const badHygieneSummary = await request.get('/api/hygiene/summary', { headers: badHeaders });
  expect(badHygieneSummary.status()).toBe(401);

  const badImport = await request.post('/api/notes/import', {
    headers: badHeaders,
    data: { notes: [{ content: 'Unauthorized note' }] },
  });
  expect(badImport.status()).toBe(401);

  const recall = await request.post('/api/recall', { data: { query: 'night ferry' } });
  expect(recall.status()).toBe(401);
  const verify = await request.post('/api/recall/verify', { data: {} });
  expect(verify.status()).toBe(401);
  const mcp = await request.post('/mcp', { data: {} });
  expect(mcp.status()).toBe(401);

  const secretsNoAuth = await request.get('/api/secrets/status');
  expect(secretsNoAuth.status()).toBe(401);
});
