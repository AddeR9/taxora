// Private Railway worker HTTP adapter. No public domain or CORS. Every
// privileged call requires server secret. User cookies stay on Taxora API.
import { createServer } from 'node:http';
import { createHash, timingSafeEqual } from 'node:crypto';
import { AkarnetBrowserBroker } from './browser-broker.mjs';
import { EncryptedAkarnetSessionVault } from './encrypted-session-vault.mjs';
import { EncryptedAkarnetReportVault } from './encrypted-report-vault.mjs';
import { createAkarnetCloudCollector } from './report-collector.mjs';

const sha = data => createHash('sha256').update(data).digest();
const compareSecret = (left, right) => typeof right === 'string' &&
  Buffer.byteLength(right, 'utf8') >= 32 &&
  timingSafeEqual(sha(left), sha(right));
const uuid = s => typeof s === 'string' &&
  /^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i.test(s);
const sid = s => typeof s === 'string' && /^[A-Za-z0-9_-]{43}$/.test(s);

function send(res, status, value, type = 'application/json') {
  res.writeHead(status, {
    'Content-Type': type, 'Cache-Control': 'no-store, private',
    'X-Content-Type-Options': 'nosniff', 'Referrer-Policy': 'no-referrer'
  });
  res.end(type === 'application/json' ? JSON.stringify(value) : value);
}
async function readJson(req) {
  let chunks = [], total = 0;
  for await (const chunk of req) {
    total += chunk.length;
    if (total > 4096) throw new Error('invalid_body');
    chunks.push(chunk);
  }
  try { return JSON.parse(Buffer.concat(chunks).toString('utf8')); }
  catch { throw new Error('invalid_body'); }
}

// Handler intentionally injectable for authorization and transport tests.
export function createWorkerHandler({ broker, secret, hasSession, collector, reports }) {
  if (typeof secret !== 'string' || Buffer.byteLength(secret) < 32)
    throw new Error('worker_secret_missing');
  return async (req, res) => {
    if (req.url === '/health' && req.method === 'GET') {
      return send(res, 200, { status: 'ok' });
    }
    if (!compareSecret(secret, req.headers['x-taxora-worker-key']))
      return send(res, 401, { message: 'unauthorized' });

    const u = new URL(req.url ?? '/', 'http://localhost');
    try {
      if (u.pathname === '/v1/collection' && req.method === 'POST') {
        if (!collector) return send(res, 503, {message:'collection_disabled'});
        const input = await readJson(req);
        if (!input || ![input.organizationId,input.userId,input.runId].every(uuid) ||
            !/^20\d{2}-(0[1-9]|1[0-2])$/.test(input.period || ''))
          return send(res,400,{message:'invalid_request'});
        // The trusted API has already checked membership, reporting center
        // and created a unique DB SyncRun before calling this endpoint.
        void collector.collect(input).catch(() => {});
        return send(res,202,{queued:true});
      }
      const archived = /^\/v1\/reports\/([a-f0-9-]{36})\/([a-f0-9-]{36})$/.exec(u.pathname);
      if (archived && req.method === 'GET') {
        if (!reports || !uuid(archived[1]) || !uuid(archived[2]))
          return send(res,404,{message:'not_found'});
        const file=await reports.load(archived[1],archived[2]);
        if (!file) return send(res,404,{message:'not_found'});
        return send(res,200,file.bytes,
          file.extension === '.xlsx'
            ? 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet'
            : 'application/vnd.ms-excel');
      }
      if (u.pathname === '/v1/sessions' && req.method === 'POST') {
        const input = await readJson(req);
        if (!input || !uuid(input.organizationId) || !uuid(input.userId) ||
            !uuid(input.grantId) || !sid(input.grantToken) ||
            !['mobile', 'desktop', undefined].includes(input.device))
          return send(res, 400, { message: 'invalid_request' });
        const sessionId = await broker.start(input);
        return send(res, 201, { sessionId });
      }
      if (u.pathname === '/v1/sessions/status' && req.method === 'GET') {
        const org = u.searchParams.get('organizationId');
        if (!uuid(org)) return send(res, 400, { message: 'invalid_request' });
        return send(res, 200, { hasSession: await hasSession(org) });
      }
      const match = /^\/v1\/sessions\/([A-Za-z0-9_-]{43})(?:\/(screenshot|action|finish))?$/.exec(u.pathname);
      if (!match) return send(res, 404, { message: 'not_found' });
      const sessionId = match[1], command = match[2];
      const data = req.method === 'GET'
        ? { organizationId: u.searchParams.get('organizationId'), userId: u.searchParams.get('userId') }
        : await readJson(req);
      if (!data || !uuid(data.organizationId) || !uuid(data.userId))
        return send(res, 400, { message: 'invalid_request' });
      const scope = { sessionId, organizationId: data.organizationId, userId: data.userId };
      if (command === 'screenshot' && req.method === 'GET') {
        const bytes = await broker.screenshot(scope);
        return send(res, 200, bytes, 'image/png');
      }
      if (command === 'action' && req.method === 'POST') {
        if (data.kind === 'click') await broker.click(scope, { x: data.x, y: data.y });
        else if (data.kind === 'type') await broker.type(scope, data.text);
        else if (data.kind === 'key') await broker.key(scope, data.key);
        else if (data.kind === 'scroll') await broker.scroll(scope, data.deltaY);
        else return send(res, 400, { message: 'invalid_action' });
        return send(res, 200, { ok: true });
      }
      if (command === 'finish' && req.method === 'POST') {
        const result = await broker.finish(scope);
        return send(res, 200, result);
      }
      if (!command && req.method === 'DELETE') {
        await broker.close(scope);
        return send(res, 200, { closed: true });
      }
      return send(res, 404, { message: 'not_found' });
    } catch (error) {
      const message = error?.message;
      const expected = new Set(['session_not_found', 'session_expired',
        'session_busy', 'broker_busy', 'grant_not_authorized',
        'identity_mismatch', 'account_already_linked', 'navigation_blocked', 'login_redirect_not_allowed', 'invalid_input',
        'invalid_body']);
      const status = message === 'broker_busy' || message === 'session_busy' ? 409
        : message === 'session_not_found' || message === 'session_expired' ? 404
        : message === 'grant_not_authorized' || message === 'identity_mismatch' || message === 'account_already_linked' ? 403
        : expected.has(message) ? 400 : 503;
      // NEVER log exception messages or request bodies (may include passwords).
      return send(res, status, { message: expected.has(message) ? message : 'browser_unavailable' });
    }
  };
}

async function start() {
  const secret = process.env.AKARNET_WORKER_SECRET ?? '';
  const api = process.env.TAXORA_API_PRIVATE_URL ?? '';
  if (Buffer.byteLength(secret) < 32 || !/^http:\/\/[a-z0-9.-]+\.railway\.internal(?::\d+)?$/.test(api))
    throw new Error('worker_private_configuration_missing');
  const vault = new EncryptedAkarnetSessionVault({
    folder: process.env.AKARNET_SESSION_DIR || '/data/sessions',
    keyBase64: process.env.AKARNET_SESSION_KEY
  });
  async function callApi(route, payload) {
    const response = await fetch(api + '/api/account/akarnet/cloud-login/' + route, {
      method: 'POST', signal: AbortSignal.timeout(20000),
      headers: { 'Content-Type': 'application/json', 'X-Taxora-Worker-Key': secret },
      body: JSON.stringify(payload)
    });
    if (route === 'verify-identity' && response.status === 409) {
      const result = await response.json().catch(() => null);
      if (result?.code === 'account_already_linked') throw new Error('account_already_linked');
    }
    if (route === 'verify-identity' && !response.ok && response.status !== 403)
      throw new Error('identity_verification_unavailable');
    return response.ok;
  }
  const { chromium } = await import('playwright');
  const broker = new AkarnetBrowserBroker({
    browserLauncher: () => chromium.launch({ headless: true, args: ['--no-sandbox'] }),
    allowedAuthHosts: (process.env.AKARNET_AUTH_ALLOWED_HOSTS || '')
      .split(',').map(x => x.trim().toLowerCase()).filter(Boolean),
    redeemGrant: ({ grantId, organizationId, userId, grantToken }) =>
      callApi('redeem', { grantId, organizationId, userId, token: grantToken }),
    confirmIdentity: ({ organizationId, userId, authenticatedEmail }) =>
      callApi('verify-identity', { organizationId, userId, authenticatedEmail }),
    saveVerifiedSession: async ({ organizationId, userId, storageState }) => {
      await vault.save(organizationId, storageState);
      if (!await callApi('session-saved', { organizationId, userId }))
        throw new Error('session_confirmation_failed');
    }
  });
  const reports=new EncryptedAkarnetReportVault({
    folder:process.env.AKARNET_REPORT_DIR || '/data/sessions/reports',
    masterKeyBase64:process.env.AKARNET_SESSION_KEY
  });
  const collector=createAkarnetCloudCollector({
    sessionVault:vault,reportVault:reports,
    verifyIdentity:({organizationId,userId,runId,email})=>
      callApi('../cloud-sync/verify',{organizationId,userId,runId,email}),
    updateRun:({organizationId,userId,runId,status,...details})=>
      callApi('../cloud-sync/event',{organizationId,userId,runId,status,...details})
  });
  const server = createServer(createWorkerHandler({
    broker, secret, hasSession: org => vault.has(org), collector, reports
  }));
  const port = Number(process.env.PORT || 8080);
  server.listen(port, '0.0.0.0');
  for (const signal of ['SIGTERM', 'SIGINT']) {
    process.once(signal, () => {
      server.close();
      void broker.closeAll().finally(() => { process.exitCode = 0; });
    });
  }
}
if (process.argv[1]?.endsWith('/broker-service.mjs')) {
  start().catch(() => {
    // Fail closed; config failures have no secret detail in logs.
    process.stderr.write('akarnet_worker_startup_failed\n');
    process.exitCode = 1;
  });
}
