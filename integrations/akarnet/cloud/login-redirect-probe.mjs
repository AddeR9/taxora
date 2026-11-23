// Diagnostic: visit Åkarnet public homepage and click Logga in, WITHOUT
// entering credentials. Emit hostnames only — never URL paths, queries,
// fragments, page contents, cookies, headers or user data.
import { chromium } from 'playwright';

const hosts = new Set();
const resourceHosts = new Set();
const addHost = value => {
  try {
    const url = new URL(value);
    if (url.protocol === 'https:') hosts.add(url.hostname.toLowerCase());
  } catch { /* no URL */ }
};
let browser;
try {
  browser = await chromium.launch({ headless: true, args: ['--no-sandbox'] });
  const context = await browser.newContext({ acceptDownloads: false });
  context.on('page', page => {
    page.on('framenavigated', frame => {
      if (frame === page.mainFrame()) addHost(frame.url());
    });
    page.on('request', request => {
      try {
        const url = new URL(request.url());
        if (url.protocol === 'https:') resourceHosts.add(url.hostname.toLowerCase());
      } catch { /* ignore non-HTTPS request */ }
      if (request.isNavigationRequest()) addHost(request.url());
    });
  });
  const page = await context.newPage();
  await page.goto('https://akarnet.se/', {
    waitUntil: 'domcontentloaded', timeout: 25000
  });
  const byRole = page.getByRole('button', { name: /^Logga in$/i }).first();
  const byText = page.getByText('Logga in', { exact: true }).first();
  const login = await byRole.count() ? byRole : byText;
  await login.click({ timeout: 12000, noWaitAfter: true });
  await page.waitForTimeout(2500);
  addHost(page.url());
  console.log('akarnet_public_login_navigation_hosts=' +
    JSON.stringify([...hosts].sort()));
  console.log('akarnet_public_login_resource_hosts=' +
    JSON.stringify([...resourceHosts].sort()));
  const controls = await page.locator('input[type="email"], input[type="password"], input[id*="signInName"]').count();
  console.log('akarnet_public_login_form_controls=' + controls);
} catch (error) {
  // No raw browser errors: they can contain redirect URLs with auth tokens.
  console.log('akarnet_public_login_probe_incomplete=' +
    (error?.name ?? 'Error'));
  console.log('akarnet_public_login_navigation_hosts=' +
    JSON.stringify([...hosts].sort()));
  process.exitCode = 1;
} finally {
  await browser?.close().catch(() => {});
}
