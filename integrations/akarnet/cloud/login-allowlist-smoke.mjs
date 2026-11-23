// No-credential integration smoke test: real Åkarnet public login button
// must navigate through the SAME strict browser broker route allowlist and
// render Semel's login inputs. Never emit auth URL paths/query/cookies/forms.
import { chromium } from 'playwright';
import { randomUUID } from 'node:crypto';
import { AkarnetBrowserBroker } from './browser-broker.mjs';

let browser;
let broker;
let page;
try {
  broker = new AkarnetBrowserBroker({
    allowedAuthHosts: ['semelb2cad.b2clogin.com', 'aadcdn.msftauthimages.net'],
    redeemGrant: async () => true, // only inside CI, no API or secrets
    confirmIdentity: async () => false,
    saveVerifiedSession: async () => { throw new Error('unexpected_session_save'); },
    browserLauncher: async () => {
      browser = await chromium.launch({ headless: true, args: ['--no-sandbox'] });
      return {
        close: () => browser.close(),
        newContext: async options => {
          const context = await browser.newContext(options);
          return {
            route: (...args) => context.route(...args),
            storageState: () => context.storageState(),
            newPage: async () => {
              page = await context.newPage();
              return page;
            }
          };
        }
      };
    }
  });
  const organizationId = randomUUID(), userId = randomUUID();
  const device = process.env.TEST_MOBILE === '1' ? 'mobile' : 'desktop';
  const sessionId = await broker.start({ organizationId, userId,
    grantToken: 'public-site-smoke-only', device });
  const byRole = page.getByRole('button', { name: /^Logga in$/i }).first();
  const button = await byRole.count() ? byRole
    : page.getByText('Logga in', { exact: true }).first();
  await button.click({ timeout: 15000, noWaitAfter: true });
  await page.waitForURL(url => url.protocol === 'https:' &&
    url.hostname === 'semelb2cad.b2clogin.com', { timeout: 20000 });
  const passwordFields = page.locator('input[type=password]');
  await passwordFields.first().waitFor({ state: 'visible', timeout: 20000 });
  const screenshot = await broker.screenshot({ sessionId, organizationId, userId });
  if (!Buffer.isBuffer(screenshot) || screenshot.length < 1000)
    throw new Error('missing_auth_form_screenshot');
  // Exercise the SAME coordinate-based click used by Taxora's remote screenshot
  // UI, but with empty fields. This triggers only local required-field
  // validation; it cannot authenticate or test a real customer's credentials.
  const submit = page.getByRole('button', { name: /^Sign in$/i }).first();
  if (!await submit.count()) throw new Error('signin_button_missing');
  const bounds = await submit.boundingBox();
  if (!bounds) throw new Error('signin_button_not_visible');
  await broker.click({ sessionId, organizationId, userId }, {
    x: Math.round(bounds.x + bounds.width / 2),
    y: Math.round(bounds.y + bounds.height / 2)
  });
  const afterClick = await broker.screenshot({ sessionId, organizationId, userId });
  if (!Buffer.isBuffer(afterClick) || afterClick.length < 1000)
    throw new Error('signin_screenshot_not_available');
  console.log('akarnet_empty_signin_click_and_screenshot_ok_' + device);
  console.log('akarnet_strict_allowlist_auth_form_visible');
} catch (error) {
  // Error codes only; never logs URLs, HTML, typed credentials or page contents.
  console.log('akarnet_strict_allowlist_auth_form_failed=' +
    (error?.name ?? 'Error'));
  process.exitCode = 1;
} finally {
  await broker?.closeAll().catch(() => {});
  await browser?.close().catch(() => {});
}
