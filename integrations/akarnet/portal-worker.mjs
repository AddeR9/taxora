// Private, local-development bridge process. Started by Taxora.Api, never by a browser.
// The account email is sent only over the child process's private stdout pipe
// to the API, which stores a server-keyed HMAC fingerprint (not plaintext).
import { chromium } from 'playwright';
import { createHash, randomUUID } from 'node:crypto';
import { createReadStream, promises as fs } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { createInterface } from 'node:readline';
import { extractAuthenticatedEmail, matchOrCreateBinding } from './identity.mjs';
import { isAkarnetUrl, validPeriod } from './file-utils.mjs';
import { previousClosedMonth, exportPreviousMonth } from './monthly-flow.mjs';

const period = process.argv[2];
const folder = process.argv[3];
const expected = previousClosedMonth();
const emit = event => process.stdout.write(JSON.stringify(event) + '\n');
const fail = code => { emit({ type: 'failed', code }); process.exitCode = 1; };
let browser;
let status = 'startup';
const lines = createInterface({ input: process.stdin, crlfDelay: Infinity });
let authenticatedEmail;

function authorizationFromServer() {
  return new Promise((resolve, reject) => {
    const timeout = setTimeout(() => reject(new Error('authorization_timeout')), 30000);
    lines.once('line', line => {
      clearTimeout(timeout);
      try {
        const answer = JSON.parse(line);
        resolve(answer?.allow === true);
      } catch { resolve(false); }
    });
    lines.once('close', () => {
      clearTimeout(timeout);
      reject(new Error('authorization_closed'));
    });
  });
}

async function verifiedEmail(page) {
  if (!isAkarnetUrl(page.url()) || page.isClosed()) return null;
  return extractAuthenticatedEmail(await page.evaluate(() => document.body?.innerText ?? ''));
}

try {
  if (!validPeriod(period) || period !== expected.period ||
    !path.isAbsolute(folder) || process.argv.length !== 4)
    throw new Error('invalid_input');

  browser = await chromium.launch({ channel: 'chrome', headless: false });
  const context = await browser.newContext({ acceptDownloads: true });
  const page = await context.newPage();
  await page.goto('https://akarnet.se/', { waitUntil: 'domcontentloaded', timeout: 30000 });
  status = 'awaiting_login';
  emit({ type: 'awaiting_login' });

  await page.waitForFunction(
    () => /Inloggad\s+som\s*:\s*[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}/i
      .test(document.body?.innerText ?? ''),
    null, { timeout: 300000 }
  );
  authenticatedEmail = await verifiedEmail(page);
  if (!authenticatedEmail) throw new Error('invalid_identity');

  // Keep the original local pilot binding. A different email is rejected.
  const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
  const bindingFile = path.join(root, '.local', 'akarnet', 'account-binding.json');
  const localMatch = await matchOrCreateBinding(bindingFile, authenticatedEmail);
  if (localMatch === 'mismatch') throw new Error('account_mismatch');

  status = 'authorizing';
  emit({ type: 'authenticated', email: authenticatedEmail });
  const allow = await authorizationFromServer();
  if (!allow) throw new Error('account_mismatch');

  // Cross-check the account after navigation as well. The API has already
  // authorized this identity; no export if the session silently changes.
  status = 'fetching';
  emit({ type: 'fetching' });
  const download = await exportPreviousMonth(page, expected);
  const postExportEmail = await verifiedEmail(page);
  if (postExportEmail !== authenticatedEmail) throw new Error('account_mismatch');

  if (download === null) {
    // A fresh, unfiltered Åkarnet search confirmed zero matches.
    // There is no Excel file and no fabricated bookkeeping amounts.
    status = 'complete';
    emit({ type: 'empty_verified' });
    emit({ type: 'completed' });
  } else {
  const ext = path.extname(download.suggestedFilename()).toLowerCase();
  if (ext !== '.xls' && ext !== '.xlsx') throw new Error('export_failed');
  await fs.mkdir(folder, { recursive: true, mode: 0o700 });
  const filepath = path.join(folder, `akarnet_${period}_${randomUUID()}${ext}`);
  await download.saveAs(filepath);
  const stat = await fs.stat(filepath);
  if (stat.size === 0 || stat.size > 50 * 1024 * 1024) throw new Error('export_failed');
  const hash = createHash('sha256');
  for await (const chunk of createReadStream(filepath)) hash.update(chunk);
  emit({ type: 'downloaded', path: filepath, sha256: hash.digest('hex'), bytes: stat.size });
  status = 'complete';
  emit({ type: 'completed' });
  }
} catch (error) {
  const code = error.message === 'account_mismatch' ? 'account_mismatch' :
    error.message === 'invalid_input' ? 'invalid_input' :
    status === 'awaiting_login' ? 'login_failed_or_timeout' :
    status === 'fetching' && /period|SAMMANSTÄLLNING|inga körpass|träffar/i.test(error.message)
      ? 'period_not_verified' : 'export_failed';
  fail(code);
} finally {
  lines.close();
  if (browser) await browser.close().catch(() => {});
}
