// DexPanel agent end-to-end smoke test (Node 22+, no dependencies).
//
// Usage (HTTPS: let Node trust the agent's local root certificate first):
//   $env:NODE_EXTRA_CA_CERTS = "C:\ProgramData\DexPanel\certs\ca.cer"
//   node scripts/smoke-test.mjs --url https://192.168.1.50:8443 --http http://192.168.1.50:8420 --config C:\ProgramData\DexPanel\agent.json
//   node scripts/smoke-test.mjs --url http://127.0.0.1:8420 --token <token>      (agent with requireHttps: false)
//
// Exercises /api/health, /api/info and the /ws protocol: authentication, validation, heartbeat,
// duplicate-connection replacement and same-origin enforcement.

import { readFileSync } from 'node:fs';
import http from 'node:http';
import https from 'node:https';

const args = Object.fromEntries(
  process.argv.slice(2).reduce((acc, a, i, arr) => (a.startsWith('--') ? [...acc, [a.slice(2), arr[i + 1]]] : acc), []),
);
const base = (args.url ?? 'http://127.0.0.1:8420').replace(/\/$/, '');
const token = args.token ?? (args.config ? JSON.parse(readFileSync(args.config, 'utf8')).pairingToken : undefined);
if (!token) {
  console.error('Provide --token <token> or --config <path to agent.json>');
  process.exit(2);
}
const wsUrl = base.replace(/^http/, 'ws') + '/ws';

let failures = 0;
async function test(name, fn) {
  const started = Date.now();
  try {
    await fn();
    console.log(`  ✓ ${name} (${Date.now() - started} ms)`);
  } catch (err) {
    failures++;
    console.log(`  ✗ ${name}\n      ${err.message}`);
  }
}
function assert(cond, msg) {
  if (!cond) throw new Error(msg);
}

/** Opens a socket and records every message and the close event. */
function connect() {
  const ws = new WebSocket(wsUrl);
  const messages = [];
  const waiters = [];
  let closeInfo = null;
  ws.addEventListener('message', (e) => {
    const msg = JSON.parse(e.data);
    messages.push(msg);
    waiters.splice(0).forEach((w) => w());
  });
  ws.addEventListener('close', (e) => {
    closeInfo = { code: e.code, reason: e.reason };
    waiters.splice(0).forEach((w) => w());
  });
  const opened = new Promise((res, rej) => {
    ws.addEventListener('open', res, { once: true });
    ws.addEventListener('error', () => rej(new Error('WebSocket failed to open')), { once: true });
  });
  async function until(pred, timeoutMs, label) {
    const deadline = Date.now() + timeoutMs;
    while (true) {
      const hit = pred();
      if (hit) return hit;
      const left = deadline - Date.now();
      if (left <= 0) throw new Error(`Timed out waiting for ${label}`);
      await new Promise((res) => {
        const t = setTimeout(res, left);
        waiters.push(() => {
          clearTimeout(t);
          res();
        });
      });
    }
  }
  return {
    ws,
    messages,
    opened,
    send: (obj) => ws.send(typeof obj === 'string' ? obj : JSON.stringify(obj)),
    nextOfType: (type, timeoutMs = 5000) => until(() => messages.find((m) => m.type === type), timeoutMs, `'${type}'`),
    closed: (timeoutMs = 8000) => until(() => closeInfo, timeoutMs, 'close'),
  };
}

const auth = (clientId, t = token) => ({ v: 1, type: 'auth', token: t, clientId });
const randomId = () => 'smoke-' + Math.random().toString(36).slice(2, 12);

console.log(`DexPanel smoke test → ${base}\n`);

let heartbeatSeconds = 10;

await test('GET /api/health returns ok', async () => {
  const r = await fetch(`${base}/api/health`);
  assert(r.status === 200, `status ${r.status}`);
  const j = await r.json();
  assert(j.status === 'ok' && j.schemaVersion === 1, JSON.stringify(j));
  assert(r.headers.get('x-content-type-options') === 'nosniff', 'missing security headers');
});

await test('GET /api/info rejects missing / wrong token', async () => {
  assert((await fetch(`${base}/api/info`)).status === 401, 'expected 401 without token');
  const r = await fetch(`${base}/api/info`, { headers: { Authorization: 'Bearer wrong-token-wrong-token-wrong-token' } });
  assert(r.status === 401, 'expected 401 with wrong token');
});

await test('GET /api/info returns host info with token', async () => {
  const r = await fetch(`${base}/api/info`, { headers: { Authorization: `Bearer ${token}` } });
  assert(r.status === 200, `status ${r.status}`);
  const j = await r.json();
  assert(typeof j.hostname === 'string' && j.hostname.length > 0, 'hostname missing');
  assert(Array.isArray(j.enabledModules), 'enabledModules missing');
  heartbeatSeconds = j.heartbeatIntervalSeconds;
});

await test('GET /api/dashboard-config needs the token; returns JSON or 204 (no dashboard.json)', async () => {
  assert((await fetch(`${base}/api/dashboard-config`)).status === 401, 'expected 401 without token');
  const r = await fetch(`${base}/api/dashboard-config`, { headers: { Authorization: `Bearer ${token}` } });
  assert(r.status === 200 || r.status === 204, `status ${r.status} (422 means dashboard.json is invalid)`);
  if (r.status === 200) {
    const j = await r.json();
    assert(j && typeof j === 'object' && !Array.isArray(j), 'not a JSON object');
  }
});

await test('Unknown /api route returns 404 (not the SPA)', async () => {
  assert((await fetch(`${base}/api/does-not-exist`)).status === 404, 'expected 404');
});

await test('WS: wrong token → auth_failed + close 1008', async () => {
  const c = connect();
  await c.opened;
  c.send(auth(randomId(), 'x'.repeat(43)));
  const err = await c.nextOfType('error');
  assert(err.code === 'auth_failed', `code ${err.code}`);
  const close = await c.closed();
  assert(close.code === 1008, `close code ${close.code}`);
});

await test('WS: first message not auth → auth_required', async () => {
  const c = connect();
  await c.opened;
  c.send({ v: 1, type: 'pong', ts: 1 });
  const err = await c.nextOfType('error');
  assert(err.code === 'auth_required', `code ${err.code}`);
  await c.closed();
});

await test('WS: malformed / unknown-field / wrong-version messages rejected', async () => {
  for (const [payload, expected] of [
    ['not json', 'invalid_message'],
    [{ v: 1, type: 'auth', token, clientId: randomId(), extra: 1 }, 'invalid_message'],
    [{ v: 2, type: 'auth', token, clientId: randomId() }, 'unsupported_version'],
    [{ v: 1, type: 'auth', token, clientId: 'bad id!' }, 'invalid_message'],
  ]) {
    const c = connect();
    await c.opened;
    c.send(payload);
    const err = await c.nextOfType('error');
    assert(err.code === expected, `${JSON.stringify(payload)} → ${err.code}, expected ${expected}`);
    await c.closed();
  }
});

await test('WS: valid auth → hello', async () => {
  const c = connect();
  await c.opened;
  c.send(auth(randomId()));
  const hello = await c.nextOfType('hello');
  assert(hello.v === 1 && hello.hostname && hello.sessionId, JSON.stringify(hello));
  assert(Array.isArray(hello.enabledModules), 'enabledModules missing');
  c.ws.close(1000);
  await c.closed();
});

await test('WS: hello reports sensor availability; telemetry frames stream', async () => {
  const c = connect();
  await c.opened;
  c.send(auth(randomId()));
  const hello = await c.nextOfType('hello');
  assert(hello.environment && typeof hello.environment.isElevated === 'boolean', 'hello.environment missing');
  assert(hello.sensors && typeof hello.sensors === 'object', 'hello.sensors missing');

  const t = await c.nextOfType('telemetry', 4000);
  assert(t.v === 1 && typeof t.seq === 'number' && typeof t.ts === 'number', JSON.stringify(t).slice(0, 200));
  for (const key of ['cpu', 'gpu', 'ram', 'storage', 'network', 'processes']) assert(key in t, `telemetry.${key} missing (must be null, not absent)`);

  // A second frame proves the stream is continuous.
  const before = c.messages.filter((m) => m.type === 'telemetry').length;
  await new Promise((r) => setTimeout(r, 2200));
  const after = c.messages.filter((m) => m.type === 'telemetry').length;
  assert(after > before, 'no further telemetry frames');

  const summary = (o) => (o ? Object.entries(o).filter(([k]) => k !== 'cores').map(([k, v]) => `${k}=${v}`).join(' ') : 'null');
  const last = c.messages.filter((m) => m.type === 'telemetry').at(-1);
  console.log(`      cpu: ${summary(last.cpu)}\n      gpu: ${summary(last.gpu)}\n      ram: ${summary(last.ram)}`);
  for (const d of last.storage?.drives ?? []) console.log(`      drive ${d.name}: ${d.freeGB} GB free of ${d.totalGB}, read=${d.readBps} write=${d.writeBps} active=${d.activePct}`);
  console.log(`      network: ${summary(last.network)}`);
  const top = (list) => (list ? list.map((p) => `${p.name}(${p.cpuPct ?? '-'}%, ${Math.round(p.memoryMB)} MB)`).join(', ') : 'measuring');
  console.log(`      top CPU: ${top(last.processes?.byCpu)}\n      top RAM: ${top(last.processes?.byMemory)}`);
  const missing = Object.entries(hello.sensors).filter(([, v]) => v !== 'ok');
  if (missing.length) console.log(`      not available: ${missing.map(([k, v]) => `${k} (${v})`).join(', ')}`);
  c.ws.close(1000);
  await c.closed();
});

await test('WS: server pings, client pong keeps the session alive', async () => {
  const c = connect();
  await c.opened;
  c.send(auth(randomId()));
  await c.nextOfType('hello');
  const ping = await c.nextOfType('ping', heartbeatSeconds * 1500 + 1000);
  assert(typeof ping.ts === 'number', 'ping.ts missing');
  c.send({ v: 1, type: 'pong', ts: ping.ts });
  c.ws.close(1000);
  await c.closed();
});

await test('WS: same clientId reconnecting replaces the old session (no duplicates)', async () => {
  const id = randomId();
  const a = connect();
  await a.opened;
  a.send(auth(id));
  await a.nextOfType('hello');

  const b = connect();
  await b.opened;
  b.send(auth(id));
  await b.nextOfType('hello');

  const err = await a.nextOfType('error');
  assert(err.code === 'replaced', `code ${err.code}`);
  await a.closed();

  const info = await (await fetch(`${base}/api/info`, { headers: { Authorization: `Bearer ${token}` } })).json();
  assert(info.connectedClients === 1, `connectedClients = ${info.connectedClients}, expected 1`);
  b.ws.close(1000);
  await b.closed();
});

await test('WS: cross-origin upgrade is refused (403)', async () => {
  const u = new URL(wsUrl.replace(/^ws/, 'http'));
  const status = await new Promise((resolve, reject) => {
    const req = (u.protocol === 'https:' ? https : http).request({
      host: u.hostname,
      port: u.port,
      path: '/ws',
      headers: {
        Connection: 'Upgrade',
        Upgrade: 'websocket',
        'Sec-WebSocket-Version': '13',
        'Sec-WebSocket-Key': Buffer.from('0123456789abcdef').toString('base64'),
        Origin: 'http://evil.example',
      },
    });
    req.on('response', (res) => resolve(res.statusCode));
    req.on('upgrade', () => resolve(101));
    req.on('error', reject);
    req.end();
  });
  assert(status === 403, `status ${status}`);
});

if (args.http) {
  const plain = args.http.replace(/\/$/, '');
  await test('HTTP: setup page and public CA certificate are served', async () => {
    const page = await fetch(`${plain}/setup`);
    assert(page.status === 200 && (await page.text()).includes('ca.cer'), `setup ${page.status}`);
    const cer = await fetch(`${plain}/ca.cer`);
    assert(cer.status === 200, `ca.cer ${cer.status}`);
    assert(cer.headers.get('content-type') === 'application/x-x509-ca-cert', `type ${cer.headers.get('content-type')}`);
    const body = Buffer.from(await cer.arrayBuffer());
    assert(!body.toString('latin1').includes('PRIVATE'), 'certificate file must not contain a private key');
  });

  await test('HTTP: dashboard redirects to HTTPS; API and WebSocket refused over plain HTTP', async () => {
    const r = await fetch(`${plain}/`, { redirect: 'manual' });
    assert([302, 307, 308].includes(r.status) && r.headers.get('location')?.startsWith('https://'), `status ${r.status} → ${r.headers.get('location')}`);
    const api = await fetch(`${plain}/api/info`, { headers: { Authorization: `Bearer ${token}` } });
    assert(api.status === 403, `/api/info over http → ${api.status}`);
    const ws = new WebSocket(plain.replace(/^http/, 'ws') + '/ws');
    const outcome = await new Promise((res) => {
      ws.addEventListener('open', () => res('open'));
      ws.addEventListener('error', () => res('refused'));
    });
    assert(outcome === 'refused', 'WebSocket over plain HTTP must be refused');
  });
}

await test('WS: no auth within 5 s → connection closed', async () => {
  const c = connect();
  await c.opened;
  await c.closed(8000);
});

await test('WS: client that stops answering pings is dropped', async () => {
  const c = connect();
  await c.opened;
  c.send(auth(randomId()));
  await c.nextOfType('hello');
  // Never pong. Server timeout is 3 heartbeat intervals (+1 tick of slack, +close grace).
  await c.closed(heartbeatSeconds * 4000 + 5000);
});

console.log(failures === 0 ? '\nAll checks passed.' : `\n${failures} check(s) failed.`);
process.exit(failures === 0 ? 0 : 1);
