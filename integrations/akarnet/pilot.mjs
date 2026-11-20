import { chromium } from 'playwright';
import { createHash, randomUUID } from 'node:crypto';
import { createReadStream } from 'node:fs';
import { promises as fs } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { allowedExtension, isAkarnetUrl, validPeriod } from './file-utils.mjs';

// Local proof of concept, run by the account owner. No API/database writes.
// In particular, do not import a Chrome profile or export cookies/storageState.
const period = process.argv[2];
if (!validPeriod(period) || process.argv.length !== 3) {
  console.error('Användning: npm run capture -- 2026-10');
  process.exitCode = 2;
} else {
  await run(period);
}

async function run(period) {
  const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
  const folder = path.join(root, '.local', 'akarnet', period);
  const manifest = path.join(folder, 'downloads.ndjson');
  await fs.mkdir(folder, { recursive: true });

  let browser;
  try {
    // Launch a separate Chrome session. Never attach to the user's regular profile.
    browser = await chromium.launch({ channel: 'chrome', headless: false });
  } catch {
    console.error('Kunde inte starta Chrome. Kontrollera att Google Chrome är installerat.');
    process.exitCode = 1;
    return;
  }

  let queue = Promise.resolve();
  const context = await browser.newContext({ acceptDownloads: true });

  context.on('download', download => {
    // Serialize saves and manifest writes to avoid duplicate races.
    queue = queue
      .then(() => saveApprovedDownload(download, { period, folder, manifest }))
      .catch(error => console.error('Kunde inte spara rapporten:', error.message));
  });

  process.once('SIGINT', () => { void browser.close().catch(() => {}); });
  const page = await context.newPage();

  console.log('\nTaxora – lokal Åkarnet-pilot');
  console.log('1. Logga in själv i Chrome-fönstret som öppnas.');
  console.log('2. Gå till Åkarnets rapporter, välj rätt månad och klicka på export/nedladdning.');
  console.log('3. Nedladdade rapportfiler sparas enbart lokalt under:');
  console.log(folder);
  console.log('4. Stäng Chrome-fönstret när du är klar.');
  console.log('OBS: Den valda månaden verifieras ännu inte automatiskt mot filens innehåll.\n');

  try {
    await page.goto('https://akarnet.se/', { waitUntil: 'domcontentloaded', timeout: 30000 });
  } catch {
    console.warn('Kunde inte öppna startsidan direkt. Kontrollera adressen i Chrome-fönstret.');
  }

  await new Promise(resolve => browser.once('disconnected', resolve));
  await queue;
  console.log('Sessionen avslutad. Kontrollera rapporterna och perioden innan vidare behandling.');
}

async function saveApprovedDownload(download, { period, folder, manifest }) {
  // Some sites use a download URL that differs from the currently visible page.
  // Never silently capture downloads from other origins opened in the same browser.
  const pageUrl = download.page().url();
  if (!isAkarnetUrl(pageUrl)) {
    console.warn('En nedladdning från en annan webbplats ignorerades.');
    return;
  }

  const originalFilename = download.suggestedFilename();
  const extension = allowedExtension(originalFilename);
  if (!extension) {
    console.warn('Nedladdningen har okänt/otillåtet filformat och sparas inte.');
    return;
  }

  const temporary = path.join(folder, `.pending-${randomUUID()}${extension}`);
  let saved = false;
  try {
    await download.saveAs(temporary);
    const info = await fs.stat(temporary);
    if (info.size === 0) throw new Error('Tom rapportfil');

    const hash = createHash('sha256');
    for await (const chunk of createReadStream(temporary)) hash.update(chunk);
    const sha256 = hash.digest('hex');

    const previous = await fs.readFile(manifest, 'utf8').catch(error => {
      if (error.code === 'ENOENT') return '';
      throw error;
    });
    const exists = previous.split('\n').some(line => {
      if (!line.trim()) return false;
      try { return JSON.parse(line).sha256 === sha256; }
      catch { return false; }
    });
    if (exists) {
      console.log('Samma rapportfil finns redan i denna månads mapp. Dubblett hoppas över.');
      return;
    }

    const stamp = new Date().toISOString().replace(/[:.]/g, '-');
    const filename = `akarnet_${period}_${stamp}_${randomUUID().slice(0, 8)}${extension}`;
    await fs.rename(temporary, path.join(folder, filename));
    saved = true;
    const record = {
      source: 'akarnet',
      requestedPeriod: period,
      receivedAt: new Date().toISOString(),
      filename,
      originalFilename,
      bytes: info.size,
      sha256,
      status: 'downloaded_needs_period_and_account_verification'
    };
    await fs.appendFile(manifest, JSON.stringify(record) + '\n', { encoding: 'utf8' });
    console.log(`Sparade ${filename} – kontrollera period och konto manuellt.`);
  } finally {
    if (!saved) await fs.rm(temporary, { force: true }).catch(() => {});
  }
}
