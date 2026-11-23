// Linux container smoke test only: no Åkarnet login, credentials or network calls.
import { chromium } from '../node_modules/playwright/index.mjs';

let browser;
try {
  browser = await chromium.launch({ headless: true, args: ['--no-sandbox'] });
  const page = await browser.newPage();
  await page.setContent('<!doctype html><title>Taxora worker smoke</title>');
  if (await page.title() !== 'Taxora worker smoke') {
    throw new Error('browser_smoke_failed');
  }
  console.log('akarnet_browser_runtime_ok');
} catch (error) {
  console.error('akarnet_browser_runtime_failed', error?.name ?? 'Error');
  process.exitCode = 1;
} finally {
  await browser?.close();
}
