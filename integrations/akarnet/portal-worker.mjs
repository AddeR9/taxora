// Local-only worker. All credentials remain in this private subprocess and
// an encrypted organization-scoped vault owned by Taxora.Api (Windows dev).
// No browser cookies, tokens or raw external email are sent to React/logs.
import { chromium } from 'playwright';
import { createHash, randomUUID } from 'node:crypto';
import { createReadStream, promises as fs } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { createInterface } from 'node:readline';
import { extractAuthenticatedEmail, matchOrCreateBinding } from './identity.mjs';
import { isAkarnetUrl, validPeriod } from './file-utils.mjs';
import { boundsForMonth, previousClosedMonth, exportMonth } from './monthly-flow.mjs';

const period = process.argv[2];
const folder = process.argv[3];
const emit = event => process.stdout.write(JSON.stringify(event) + '\n');
const fail = code => { emit({ type: 'failed', code }); process.exitCode = 1; };
const trace = (step, result) => emit({ type: 'diagnostic', step, ...(result ? { result } : {}) });
let browser;
let status = 'startup';
const lines = createInterface({ input: process.stdin, crlfDelay: Infinity });
const messages = lines[Symbol.asyncIterator]();
let authenticatedEmail;

async function fromServer() {
  const result = await Promise.race([
    messages.next(),
    new Promise((_, reject) => setTimeout(() => reject(new Error('authorization_timeout')), 30000))
  ]);
  if (result.done) throw new Error('authorization_closed');
  return JSON.parse(result.value);
}

async function verifiedEmail(page) {
  if (!isAkarnetUrl(page.url()) || page.isClosed()) return null;
  return extractAuthenticatedEmail(await page.evaluate(() => document.body?.innerText ?? ''));
}

async function findAuthenticatedEmail(page, timeout) {
  try {
    await page.waitForFunction(() =>
      /Inloggad\s+som\s*:\s*[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}/i
        .test(document.body?.innerText ?? ''), null, { timeout });
    return await verifiedEmail(page);
  } catch { return null; }
}

function filterAkarnetState(state) {
  const allowedDomain = value => {
    const domain = (value ?? '').replace(/^\./, '').toLowerCase();
    return domain === 'akarnet.se' || domain.endsWith('.akarnet.se');
  };
  return {
    cookies: (state.cookies ?? []).filter(x => allowedDomain(x.domain)),
    origins: (state.origins ?? []).filter(x => {
      try { return new URL(x.origin).protocol === 'https:' &&
        allowedDomain(new URL(x.origin).hostname); }
      catch { return false; }
    })
  };
}

async function saveVerifiedSession(context) {
  // This state contains secrets, and travels ONLY over the private IPC pipe.
  const state = filterAkarnetState(await context.storageState());
  emit({ type: 'session_state', state });
}

try {
  if (!validPeriod(period) || !path.isAbsolute(folder) || process.argv.length !== 4)
    throw new Error('invalid_input');
  const bounds = boundsForMonth(period);
  // Server validates the permitted 2024–present date range; the worker also
  // refuses future/current months to avoid querying an incomplete period.
  if (!bounds || bounds.start >= previousClosedMonth().endExclusive)
    throw new Error('invalid_input');

  trace('worker_started');
  const init = await fromServer();
  const saved = init?.storageState && typeof init.storageState === 'string'
    ? JSON.parse(init.storageState) : null;

  // Reuse the stored session without displaying a Chrome window. A rejected
  // session automatically falls back to ONE manual reauthentication window.
  browser = await chromium.launch({ channel: 'chrome', headless: !!saved });
  let context = await browser.newContext({
    acceptDownloads: true,
    ...(saved ? { storageState: saved } : {})
  });
  let page = await context.newPage();
  await page.goto('https://akarnet.se/', {
    waitUntil: 'domcontentloaded', timeout: 30000
  });
  authenticatedEmail = saved ? await findAuthenticatedEmail(page, 8000) : null;
  trace('saved_session', authenticatedEmail ? 'valid' : 'login_needed');
  if (!authenticatedEmail) {
    if (saved) {
      emit({ type: 'session_expired' });
      await browser.close();
      browser = await chromium.launch({ channel: 'chrome', headless: false });
      context = await browser.newContext({ acceptDownloads: true });
      page = await context.newPage();
      await page.goto('https://akarnet.se/', {
        waitUntil: 'domcontentloaded', timeout: 30000
      });
    }
    status = 'awaiting_login';
    emit({ type: 'awaiting_login' });
    authenticatedEmail = await findAuthenticatedEmail(page, 300000);
    if (!authenticatedEmail) throw new Error('login_failed_or_timeout');
  }

  // Legacy local scrypt binding is still checked before server HMAC approval.
  const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
  const bindingFile = path.join(root, '.local', 'akarnet', 'account-binding.json');
  const matched = await matchOrCreateBinding(bindingFile, authenticatedEmail);
  if (matched === 'mismatch') throw new Error('account_mismatch');

  status = 'authorizing';
  emit({ type: 'authenticated', email: authenticatedEmail });
  const answer = await fromServer();
  if (answer?.allow !== true) throw new Error('account_mismatch');
  trace('identity_verified');

  await saveVerifiedSession(context); // saves even when the month has zero runs
  status = 'fetching';
  emit({ type: 'fetching' });
  const download = await exportMonth(page, bounds, trace);
  const postExportEmail = await verifiedEmail(page);
  if (postExportEmail !== authenticatedEmail) throw new Error('account_mismatch');
  trace('post_search_identity_verified');
  await saveVerifiedSession(context); // refresh rotated cookies, if any

  // No export means no proof, even if the web page displayed "Inga träffar".
  if (!download) throw new Error('missing_report_file');
  const ext = path.extname(download.suggestedFilename()).toLowerCase();
  if (ext !== '.xls' && ext !== '.xlsx') throw new Error('export_failed');
  await fs.mkdir(folder, { recursive: true, mode: 0o700 });
  const filepath = path.join(folder, `akarnet_${period}_${randomUUID()}${ext}`);
  await download.saveAs(filepath);
  const stat = await fs.stat(filepath);
  if (stat.size === 0 || stat.size > 50 * 1024 * 1024)
    throw new Error('export_failed');
  const hash = createHash('sha256');
  for await (const chunk of createReadStream(filepath)) hash.update(chunk);
  emit({ type: 'downloaded', path: filepath,
    sha256: hash.digest('hex'), bytes: stat.size });
  status = 'complete';
  emit({ type: 'completed' });

} catch (error) {
  const code = ['account_mismatch','invalid_input', 'login_failed_or_timeout',
    'period_not_verified','interval_controls_not_verified',
    'empty_month_not_verified','empty_search_no_response',
    'empty_search_not_visible','empty_search_wrong_period',
    'empty_search_filters_not_verified','missing_report_file',
    'previous_month_control_failed','search_filters_not_cleared','export_failed'].includes(error.message)
    ? error.message : status === 'awaiting_login'
      ? 'login_failed_or_timeout' : 'export_failed';
  trace('worker_error', code);
  fail(code);
} finally {
  lines.close();
  if (browser) await browser.close().catch(() => {});
}
