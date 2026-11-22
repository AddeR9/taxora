import { chromium } from 'playwright';
import { createHash, randomUUID } from 'node:crypto';
import { createReadStream } from 'node:fs';
import { promises as fs } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { allowedExtension, isAkarnetUrl, validPeriod } from './file-utils.mjs';
import { extractAuthenticatedEmail, matchOrCreateBinding } from './identity.mjs';
import { previousClosedMonth, exportPreviousMonth } from './monthly-flow.mjs';

// Local proof of concept, NOT a production entitlement or identity authority.
// Do not import an existing Chrome profile or export cookies/storageState.
const automatic = process.argv[2] === '--auto';
const bounds = automatic ? previousClosedMonth() : null;
const period = automatic ? bounds.period : process.argv[2];
if (!validPeriod(period) || process.argv.length !== 3) {
  console.error('Användning: npm run auto  |  npm run capture -- 2026-10');
  process.exitCode = 2;
} else {
  await run(period, { automatic, bounds });
}

async function authenticatedEmailOn(page) {
  if (page.isClosed() || !isAkarnetUrl(page.url())) return null;
  const visibleText = await page.evaluate(() => document.body?.innerText ?? '');
  return extractAuthenticatedEmail(visibleText);
}

async function run(period, { automatic, bounds }) {
  const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
  const base = path.join(root, '.local', 'akarnet');
  const folder = path.join(base, period);
  const bindingFile = path.join(base, 'account-binding.json');
  const manifest = path.join(folder, 'downloads.ndjson');
  await fs.mkdir(folder, { recursive: true });

  let browser;
  try {
    browser = await chromium.launch({ channel: 'chrome', headless: false });
  } catch {
    console.error('Kunde inte starta Chrome. Kontrollera att Google Chrome är installerat.');
    process.exitCode = 1;
    return;
  }

  const context = await browser.newContext({ acceptDownloads: true });
  let queue = Promise.resolve();
  let identityChecks = Promise.resolve();
  let blocked = false;
  let announced = false;
  let acceptedDownloads = 0;

  // A Playwright download event belongs to a PAGE, not to BrowserContext.
  // Register it on every new page before the user starts browsing.
  const attach = page => {
    page.on('download', download => {
      queue = queue
        .then(async () => {
          const accepted = await saveApprovedDownload(page, download, {
            period, folder, manifest, bindingFile, isBlocked: () => blocked
          });
          if (accepted) acceptedDownloads++;
        })
        .catch(error => console.error('Rapporten kunde inte sparas:', error.message));
    });
  };
  context.on('page', attach);
  const page = await context.newPage();

  // Observe the real "Inloggad som:" header once authentication succeeds.
  // Never accept a manually entered email as an external identity.
  const monitor = setInterval(() => {
    identityChecks = identityChecks.then(async () => {
      if (blocked) return;
      for (const openPage of context.pages()) {
        let email;
        try { email = await authenticatedEmailOn(openPage); }
        catch { continue; } // page may be navigating
        if (!email) continue;
        const result = await matchOrCreateBinding(bindingFile, email);
        if (result === 'mismatch') {
          blocked = true;
          console.error('STOPP: Åkarnet visar en annan e-postadress än den först bundna.');
          console.error('Inga fler rapporter sparas. Stäng fönstret och kontakta support vid legitimt kontobyte.');
          return;
        }
        if (!announced) {
          announced = true;
          console.log(result === 'created'
            ? 'Åkarnet-identiteten har bundits lokalt efter inloggning.'
            : 'Åkarnet-identiteten matchar den befintliga lokala bindningen.');
        }
      }
    }).catch(error => {
      blocked = true;
      console.error('Kontobindningen kunde inte verifieras. Hämtning stoppad:', error.message);
    });
  }, 1500);

  process.once('SIGINT', () => { void browser.close().catch(() => {}); });
  console.log('\nTaxora – lokal Åkarnet-pilot med kontobindning');
  console.log('1. Logga in själv i det separata Chrome-fönstret.');
  console.log('2. Kontrollera att Åkarnet visar "Inloggad som:" i överkanten.');
  if (automatic) {
    console.log('3. Taxora väljer själv föregående månad (' + period + '), söker och exporterar Excel.');
    console.log('4. Rör inte rapportkontrollerna medan exporten pågår.');
  } else {
    console.log('3. Välj rapportmånad och klicka på export/nedladdning.');
    console.log('4. Vänta tills terminalen visar "Sparade" innan du stänger Chrome.');
  }
  console.log('Filer sparas enbart lokalt i:', folder);
  console.log('OBS: Dokumentinnehåll och företag måste ännu granskas manuellt.\n');

  try {
    await page.goto('https://akarnet.se/', {
      waitUntil: 'domcontentloaded', timeout: 30000
    });
  } catch {
    console.warn('Kunde inte öppna Åkarnet direkt. Kontrollera startsidan i Chrome.');
  }

  if (automatic) {
    try {
      // The customer performs the real login. Start only when a fresh authenticated
      // page displays Åkarnet's own account identity; never read login form fields.
      console.log('Väntar på Åkarnet-inloggning ...');
      await page.waitForFunction(() =>
        /Inloggad\s+som\s*:\s*[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}/i
          .test(document.body?.innerText ?? ''),
      null, { timeout: 300000 });

      const email = await authenticatedEmailOn(page);
      if (!email) throw new Error('Kunde inte läsa autentiserad Åkarnet-adress.');
      const binding = await matchOrCreateBinding(bindingFile, email);
      if (binding === 'mismatch' || blocked) {
        blocked = true;
        throw new Error('Åkarnet-adressen matchar inte den bundna identiteten.');
      }

      console.log('Identiteten kontrollerad. Hämtar automatiskt:', period);
      const download = await exportPreviousMonth(page, bounds);
      await queue;
      if (blocked) throw new Error('Hämtningen stoppades av identitetskontrollen.');
      if (download === null && acceptedDownloads === 0) {
        console.log('Färdig: inga körningar för:', period, '— ingen Excel-fil behövs.');
      } else if (download !== null && acceptedDownloads === 1) {
        console.log('Automatisk Excel-hämtning klar för:', period);
      } else {
        throw new Error('Rapportresultatet kunde inte verifieras. Kontrollera loggen.');
      }
    } catch (error) {
      process.exitCode = 1;
      console.error('Automatisk månadshämtning misslyckades:', error.message);
    } finally {
      clearInterval(monitor);
      await identityChecks;
      await queue;
      await browser.close().catch(() => {});
    }
  } else {
    await new Promise(resolve => browser.once('disconnected', resolve));
    clearInterval(monitor);
    await identityChecks;
    await queue;
    console.log('Färdig. Verifiera dokumentens innehåll innan de används i bokföringen.');
  }
}

async function saveApprovedDownload(page, download,
    { period, folder, manifest, bindingFile, isBlocked }) {
  if (isBlocked() || !isAkarnetUrl(page.url())) {
    console.error('Nedladdningen stoppades: kontot är blockerat eller sidan är inte Åkarnet.');
    return;
  }

  // Fail closed: the login banner must be readable on the page that initiated
  // the export. A previously seen email in another tab is not sufficient.
  let email;
  try { email = await authenticatedEmailOn(page); }
  catch { email = null; }
  if (!email) {
    console.error('Nedladdningen stoppades: "Inloggad som" kunde inte läsas på rapportsidan.');
    return;
  }
  const match = await matchOrCreateBinding(bindingFile, email);
  if (match === 'mismatch' || isBlocked()) {
    console.error('Nedladdningen stoppades: Åkarnet-kontot matchar inte den bundna e-postadressen.');
    return;
  }

  const originalFilename = download.suggestedFilename();
  const extension = allowedExtension(originalFilename);
  if (!extension) {
    console.warn('Nedladdningen har okänt filformat och sparas inte.');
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
      console.log('Identisk rapportfil finns redan i den här månadsmappen.');
      return true;
    }
    if (isBlocked()) {
      console.error('Kontot blockerades under nedladdningen. Filen sparas inte.');
      return;
    }

    const stamp = new Date().toISOString().replace(/[:.]/g, '-');
    const filename = `akarnet_${period}_${stamp}_${randomUUID().slice(0, 8)}${extension}`;
    await fs.rename(temporary, path.join(folder, filename));
    saved = true;

    await fs.appendFile(manifest, JSON.stringify({
      source: 'akarnet',
      requestedPeriod: period,
      receivedAt: new Date().toISOString(),
      filename,
      originalFilename,
      bytes: info.size,
      sha256,
      accountBinding: 'authenticated_header_email_local_pilot',
      status: 'downloaded_needs_period_and_company_verification'
    }) + '\n', { encoding: 'utf8' });
    console.log(`Sparade ${filename} – kontrollera månad och företag.`);
    return true;
  } finally {
    if (!saved) await fs.rm(temporary, { force: true }).catch(() => {});
  }
}
