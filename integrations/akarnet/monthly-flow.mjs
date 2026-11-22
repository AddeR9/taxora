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

export async function exportPreviousMonth(page, bounds) {
  // Only operate on the URL observed in the user's real Åkarnet screenshots.
  await page.goto('https://akarnet.se/UI/ReportsMenu.aspx', {
    waitUntil: 'domcontentloaded', timeout: 30000
  });
  if (new URL(page.url()).hostname !== 'akarnet.se') {
    throw new Error('Åkarnet-sidan omdirigerade till en annan domän. Export stoppad.');
  }
  await clickVisibleControl(page, 'Förra månaden');
  await clickVisibleControl(page, 'Sök körpass');

  try {
    await page.waitForFunction(({ start, endExclusive }) => {
      const normalized = (document.body?.innerText ?? '')
        .replace(/\u00a0/g, ' ').replace(/\s+/g, ' ').toUpperCase();
      return normalized.includes(
        `SAMMANSTÄLLNING ${start} 00:00 - ${endExclusive} 00:00`
      );
    }, bounds, { timeout: 30000 });
  } catch {
    const visible = await page.locator('body').innerText().catch(() => '');
    if (/inga träffar/i.test(visible)) {
      throw new Error('Åkarnet hittade inga körpass för föregående månad. Ingen tom rapport sparas.');
    }
    throw new Error('Kunde inte verifiera rapportens start- och slutdatum. Export stoppad.');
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
