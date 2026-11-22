import { isAkarnetUrl } from './file-utils.mjs';

// Åkarnet's calendar boundaries are based on local Swedish dates.
// Pure date/summary helpers live separately from browser operations.
function partsInStockholm(now) {
  const parts = new Intl.DateTimeFormat('en-GB', {
    timeZone: 'Europe/Stockholm', year: 'numeric', month: '2-digit'
  }).formatToParts(now);
  return Object.fromEntries(parts.filter(part => part.type === 'year' || part.type === 'month')
    .map(part => [part.type, Number(part.value)]));
}

function utcMonthStart(year, monthIndex) {
  return new Date(Date.UTC(year, monthIndex, 1)).toISOString().slice(0, 10);
}

export function previousClosedMonth(now = new Date()) {
  const { year, month } = partsInStockholm(now);
  // month is 1-based. The previous month starts at monthIndex=month-2.
  const start = utcMonthStart(year, month - 2);
  const endExclusive = utcMonthStart(year, month - 1);
  return { period: start.slice(0, 7), start, endExclusive };
}

export function summaryHasExpectedPeriod(text, bounds) {
  if (typeof text !== 'string') return false;
  const normalized = text.replace(/\u00a0/g, ' ').replace(/\s+/g, ' ');
  const expected = `SAMMANSTÄLLNING ${bounds.start} 00:00 - ${bounds.endExclusive} 00:00`;
  return normalized.toUpperCase().includes(expected);
}

async function clickVisibleControl(page, label) {
  // No guessed CSS IDs: buttons and visible exact text from the real UI.
  const choices = [
    page.getByRole('button', { name: label, exact: true }),
    page.getByRole('link', { name: label, exact: true }),
    page.getByText(label, { exact: true })
  ];
  for (const candidate of choices) {
    if (await candidate.count() === 1 && await candidate.isVisible()) {
      await candidate.click({ timeout: 10000 });
      return;
    }
  }
  throw new Error(`Hittade inte en entydig Åkarnet-kontroll: ${label}. Ingen export utfördes.`);
}

// Return true only for the actual Swedish no-results message.
export function hasNoResultsMessage(text) {
  return typeof text === 'string' &&
    /(?:^|\s)inga\s+tr[aä]ffar\s*\.{0,3}(?:\s|$)/i.test(text.replace(/\u00a0/g, ' '));
}

// A wrong summary period must never be interpreted as an empty requested month.
export function hasAnotherReportPeriod(text, bounds) {
  if (typeof text !== 'string') return false;
  const normalized = text.replace(/\u00a0/g, ' ').replace(/\s+/g, ' ').toUpperCase();
  const matches = [...normalized.matchAll(/SAMMANSTÄLLNING\s+(\d{4}-\d{2}-\d{2})\s+00:00\s*-\s*(\d{4}-\d{2}-\d{2})\s+00:00/g)];
  return matches.length > 0 && !matches.some(match =>
    match[1] === bounds.start && match[2] === bounds.endExclusive);
}

async function unfilteredFullMonthSearch(page) {
  // Only the observed Åkarnet report form is accepted. If a filter or
  // unidentified value is present, do NOT claim a verified empty month.
  return page.evaluate(() => {
    const visible = element => {
      const rect = element.getBoundingClientRect();
      const css = getComputedStyle(element);
      return rect.width > 0 && rect.height > 0 &&
        css.visibility !== 'hidden' && css.display !== 'none';
    };
    const fields = [...document.querySelectorAll('input[type="text"], input[type="search"], input:not([type])')]
      .filter(visible);
    if (fields.some(input => input.value.trim())) return false;
    const selectedRadios = [...document.querySelectorAll('input[type="radio"]')]
      .filter(input => visible(input) && input.checked);
    if (selectedRadios.length !== 1) return false;
    const selected = selectedRadios[0];
    const label = selected.labels?.[0]?.textContent?.trim() ??
      selected.parentElement?.textContent?.trim() ?? '';
    if (!/^Allt$/i.test(label)) return false;
    if ([...document.querySelectorAll('input[type="checkbox"]')]
      .filter(visible).some(input => input.checked)) return false;
    const service = [...document.querySelectorAll('select')].find(select =>
      visible(select) && [...select.options].some(option =>
        /ServiceNr/i.test(option.textContent ?? '')));
    if (!service || !/ServiceNr/i.test(service.selectedOptions[0]?.textContent ?? '')) return false;
    return true;
  });
}

export async function exportPreviousMonth(page, bounds) {
  // Only operate on the URL observed in the user's real Åkarnet screenshots.
  await page.goto('https://akarnet.se/UI/ReportsMenu.aspx', {
    waitUntil: 'domcontentloaded', timeout: 30000
  });
  if (new URL(page.url()).hostname !== 'akarnet.se') {
    throw new Error('Åkarnet-sidan omdirigerade till en annan domän. Export stoppad.');
  }
  await clickVisibleControl(page, 'Förra månaden');
  // A stale "Inga träffar..." might exist before searching. An empty result
  // only counts if the CURRENT search returned a fresh Åkarnet POST response.
  const searchResponse = page.waitForResponse(response => {
    try {
      const url = new URL(response.url());
      return isAkarnetUrl(response.url()) &&
        response.request().method() === 'POST' &&
        ['document', 'xhr', 'fetch'].includes(response.request().resourceType()) &&
        url.pathname.toLowerCase().includes('reportsmenu');
    } catch { return false; }
  }, { timeout: 30000 }).catch(() => null);

  await clickVisibleControl(page, 'Sök körpass');
  try {
    await page.waitForFunction(({ start, endExclusive }) => {
      const normalized = (document.body?.innerText ?? '')
        .replace(/\u00a0/g, ' ').replace(/\s+/g, ' ').toUpperCase();
      return normalized.includes(
        `SAMMANSTÄLLNING ${start} 00:00 - ${endExclusive} 00:00`
      );
    }, bounds, { timeout: 12000 });
  } catch {
    const response = await searchResponse;
    const visible = await page.locator('body').innerText().catch(() => '');
    if (response?.ok() && hasNoResultsMessage(visible) &&
        !hasAnotherReportPeriod(visible, bounds) &&
        await unfilteredFullMonthSearch(page)) {
      // A genuinely empty period has NO file. The API stores completed_empty.
      return null;
    }
    throw new Error('Kunde inte verifiera en ofiltrerad sökning för rätt månad. Tom period sparas inte.');
  }

  const visible = await page.locator('body').innerText();
  if (!summaryHasExpectedPeriod(visible, bounds)) {
    throw new Error('Rapportperioden ändrades innan exporten. Export stoppad.');
  }
  // Registered before click so the download event cannot be missed.
  const downloading = page.waitForEvent('download', { timeout: 60000 });
  await clickVisibleControl(page, 'Exportera till Excel');
  return await downloading;
}
