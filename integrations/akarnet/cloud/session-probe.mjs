// Read-only headless probe for an EXISTING encrypted-vault session.
// Input MUST come from a privileged server-side process over stdin, not React.
// No login prompts, passwords, raw external emails or storageState in output.
import { chromium } from 'playwright';
import { validateAkarnetSession, identityMatchesHeader } from './session-identity.mjs';

let browser;
try {
  const key = process.env.AKARNET_IDENTITY_HMAC_KEY;
  const expected = process.env.AKARNET_EXPECTED_FINGERPRINT;
  // Validate secret configuration before reading any session.
  identityMatchesHeader('', expected, key);
  let input = '';
  for await (const chunk of process.stdin) {
    input += chunk;
    if (Buffer.byteLength(input, 'utf8') > 512 * 1024)
      throw new Error('invalid_storage_state');
  }
  const state = validateAkarnetSession(JSON.parse(input));
  browser = await chromium.launch({ headless: true });
  const context = await browser.newContext({ storageState: state });
  const page = await context.newPage();
  await page.goto('https://akarnet.se/', { waitUntil: 'domcontentloaded', timeout: 30000 });
  const target = new URL(page.url());
  if (target.protocol !== 'https:' ||
      !(target.hostname === 'akarnet.se' || target.hostname.endsWith('.akarnet.se')))
    throw new Error('session_not_authenticated');
  const pageText = await page.locator('body').innerText({ timeout: 10000 });
  if (!identityMatchesHeader(pageText, expected, key))
    throw new Error('session_not_authenticated_or_mismatch');
  console.log(JSON.stringify({ status: 'verified' }));
} catch (error) {
  const recognized = new Set(['invalid_storage_state', 'identity_configuration_missing',
    'session_not_authenticated', 'session_not_authenticated_or_mismatch']);
  console.log(JSON.stringify({ status: 'reconnect_required' }));
  // Never log raw errors: Playwright may include URL query tokens.
  if (!recognized.has(error?.message)) process.exitCode = 1;
  else process.exitCode = 2;
} finally {
  await browser?.close().catch(() => {});
}
