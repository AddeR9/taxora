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

export function boundsForMonth(period) {
  if (typeof period !== 'string' || !/^20\d{2}-(0[1-9]|1[0-2])$/.test(period)) return null;
  const [year, month] = period.split('-').map(Number);
  return {
    period,
    start: utcMonthStart(year, month - 1),
    endExclusive: utcMonthStart(year, month)
  };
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

// Clearing the visible free-text filters does not submit the form or reset its
// period-selection controls (unlike Åkarnet's Rensa button).
async function clearFreeTextFilters(page) {
  return page.evaluate(() => {
    const visible = input => {
      const rect = input.getBoundingClientRect();
      const style = getComputedStyle(input);
      return rect.width > 0 && rect.height > 0 &&
        style.visibility !== 'hidden' && style.display !== 'none';
    };
    const fields = [...document.querySelectorAll(
      'input[type="text"], input[type="search"], input:not([type])')];
    for (const input of fields) {
      if (!visible(input) || input.disabled || input.readOnly) continue;
      // Telerik date/time pickers are not free-text search filters.
      if (/TimeInterval(Start|End)|RadDateTimePicker/i.test(
        [input.id, input.name].filter(Boolean).join(' '))) continue;
      input.value = '';
      input.dispatchEvent(new Event('input', { bubbles: true }));
      if (input.value !== '') return 'not_cleared';
    }
    return 'cleared';
  });
}

// Verify the visible selection controls after searching. The original XLS
// is still necessary before any empty-month status can be recorded.
async function verifyResetSearchControls(page) {
  return page.evaluate(() => {
    const visible = element => {
      const rect = element.getBoundingClientRect();
      const css = getComputedStyle(element);
      return rect.width > 0 && rect.height > 0 &&
        css.visibility !== 'hidden' && css.display !== 'none';
    };
    // These are the actual filtering controls shown in Åkarnet's report page.
    // The gray boxes contain in-field prompts, so arbitrary text input values
    // are NOT evidence of active filters after a fresh "Rensa" click.
    const radios = [...document.querySelectorAll('input[type="radio"]')].filter(visible);
    const caption = input => {
      const labels = [...(input.labels ?? [])].map(label => label.textContent?.trim() ?? '');
      if (labels.length) return labels.join(' ').trim();
      for (let node = input.nextSibling; node; node = node.nextSibling) {
        if (node.nodeType === 3 && node.textContent?.trim()) return node.textContent.trim();
        if (node.nodeType === 1 && /^(LABEL|SPAN)$/i.test(node.nodeName))
          return node.textContent?.trim() ?? '';
        if (node.nodeType === 1 && node.nodeName === 'INPUT') break;
      }
      return '';
    };
    const all = radios.filter(input => /^Allt$/i.test(caption(input)));
    if (all.length !== 1 || !all[0].checked) return 'all_radio_unverified';
    if (all[0].name && radios.filter(input =>
        input.name === all[0].name && input.checked).length !== 1)
      return 'radio_group_ambiguous';
    if ([...document.querySelectorAll('input[type="checkbox"]')]
        .filter(visible).some(input => input.checked))
      return 'checkbox_filter_present';
    const service = [...document.querySelectorAll('select')].find(select =>
      visible(select) && [...select.options].some(option =>
        /ServiceNr/i.test(option.textContent ?? '')));
    // Åkarnet may omit this optional selector entirely on empty searches.
    // If present, a specific selected ServiceNr still means a filtered export.
    if (service && !/ServiceNr/i.test(service.selectedOptions[0]?.textContent ?? ''))
      return 'service_filter_present';
    return 'verified';
  });
}

// Åkarnet's actual time interval dialog contains Telerik RadDateTimePicker
// controls. Their hidden state input is NOT a user-editable date field.
// Use the registered Telerik client API, not DOM value mutation.
async function tryTelerikInterval(page, bounds) {
  return page.evaluate(({ start, endExclusive }) => {
    const pickers = { start: [], end: [] };
    for (const input of document.querySelectorAll('input')) {
      const match = /_RadDateTimePicker_TimeInterval(Start|End)$/.exec(input.id || '');
      if (match) pickers[match[1].toLowerCase()].push(input.id);
    }
    if (pickers.start.length === 0 && pickers.end.length === 0) return 'absent';
    if (pickers.start.length !== 1 || pickers.end.length !== 1 ||
        typeof window.$find !== 'function') return 'pending';

    const pairs = [[pickers.start[0], start], [pickers.end[0], endExclusive]];
    const controls = pairs.map(([id]) => window.$find(id));
    if (controls.some(control => !control ||
        typeof control.set_selectedDate !== 'function' ||
        typeof control.get_selectedDate !== 'function')) return 'pending';
    // Local civil calendar time, not UTC (avoids DST offset problems).
    const intended = pairs.map(([, iso]) => {
      const [year, month, day] = iso.split('-').map(Number);
      return new Date(year, month - 1, day, 0, 0, 0, 0);
    });
    const matches = (actual, expected) => actual instanceof Date &&
      !Number.isNaN(actual.getTime()) &&
      actual.getFullYear() === expected.getFullYear() &&
      actual.getMonth() === expected.getMonth() &&
      actual.getDate() === expected.getDate() &&
      actual.getHours() === 0 && actual.getMinutes() === 0;

    for (let i = 0; i < controls.length; i += 1) {
      controls[i].set_selectedDate(intended[i]);
      if (!matches(controls[i].get_selectedDate(), intended[i]))
        return 'invalid';
    }
    return 'ready';
  }, bounds);
}

async function selectHistoricalInterval(page, bounds) {
  await clickVisibleControl(page, 'Tidsintervall');
  // Wait briefly for the popup's real Telerik controls to initialize.
  let telerikState = 'absent';
  for (let attempt = 0; attempt < 8; attempt += 1) {
    telerikState = await tryTelerikInterval(page, bounds);
    if (telerikState === 'ready') {
      await clickVisibleControl(page, 'Set time interval');
      return;
    }
    if (telerikState === 'absent') break;
    if (telerikState === 'invalid')
      throw new Error('interval_controls_not_verified');
    if (attempt < 7) await page.waitForTimeout(400);
  }
  // A partly initialized Telerik dialog must never fall back to guesses.
  if (telerikState !== 'absent')
    throw new Error('interval_controls_not_verified');
  // Åkarnet can reveal historical date controls asynchronously after the
  // Tidsintervall click. Give the real form a short settling window, but never
  // guess which fields belong to the requested month.
  let fields = [];
  for (let attempt = 0; attempt < 8; attempt += 1) {
    fields = await page.locator('input').evaluateAll(inputs => {
    return inputs.map((input, index) => {
      const rect = input.getBoundingClientRect();
      const css = getComputedStyle(input);
      if (rect.width === 0 || rect.height === 0 ||
          css.display === 'none' || css.visibility === 'hidden') return null;
      const label = input.labels?.[0]?.textContent ?? '';
      const text = [input.id, input.name, input.placeholder, input.title,
        input.getAttribute('aria-label'), label].filter(Boolean).join(' ').toLowerCase();
      const isStart = /start.*(?:time|interval|datum|date)|(?:^|[^a-z])från|from.*(?:date|time)/i.test(text);
      const isEnd = /(?:end|slut).*(?:time|interval|datum|date)|(?:^|[^a-z])till|to.*(?:date|time)/i.test(text);
      return (isStart !== isEnd) ? { index, kind: isStart ? 'start' : 'end',
        type: (input.type || '').toLowerCase() } : null;
    }).filter(Boolean);
    });
    const startsReady = fields.filter(field => field.kind === 'start');
    const endsReady = fields.filter(field => field.kind === 'end');
    if (startsReady.length === 1 && endsReady.length === 1 &&
        startsReady[0].index !== endsReady[0].index) break;
    if (attempt < 7) await page.waitForTimeout(400);
  }
  const starts = fields.filter(field => field.kind === 'start');
  const ends = fields.filter(field => field.kind === 'end');
  if (starts.length !== 1 || ends.length !== 1 ||
      starts[0].index === ends[0].index)
    throw new Error('interval_controls_not_verified');

  for (const [field, iso] of [[starts[0], bounds.start], [ends[0], bounds.endExclusive]]) {
    const value = field.type === 'date' ? iso :
      field.type === 'datetime-local' ? iso + 'T00:00' : iso + ' 00:00';
    if (!['date','datetime-local','text','search'].includes(field.type))
      throw new Error('interval_controls_not_verified');
    const input = page.locator('input').nth(field.index);
    await input.fill(value);
    // Never launch an export when the form did not retain the intended value.
    if (await input.inputValue() !== value)
      throw new Error('interval_controls_not_verified');
  }
  await clickVisibleControl(page, 'Set time interval');
}

export async function exportMonth(page, bounds, trace = () => {}) {
  // Only operate on the URL observed in the user's real Åkarnet screenshots.
  await page.goto('https://akarnet.se/UI/ReportsMenu.aspx', {
    waitUntil: 'domcontentloaded', timeout: 30000
  });
  if (new URL(page.url()).hostname !== 'akarnet.se') {
    throw new Error('Åkarnet-sidan omdirigerade till en annan domän. Export stoppad.');
  }
  const latest = previousClosedMonth();
  const recent = bounds.period === latest.period;
  trace('period_selected', recent ? 'previous_month' : 'historical_interval');
  // Rensa caused Åkarnet to lose the Förra månaden control after clicking it.
  // Clear the actual free-text search inputs without submitting a reset.
  const cleared = await clearFreeTextFilters(page);
  trace('text_filters', cleared);
  if (cleared !== 'cleared') throw new Error('search_filters_not_cleared');
  if (recent) {
    trace('previous_month_control', 'selection_started');
    try {
      await clickVisibleControl(page, 'Förra månaden');
      trace('previous_month_control', 'selection_complete');
    } catch (error) {
      // Åkarnet control errors can include page text and URLs. Report only a
      // fixed category, never the raw Playwright exception.
      const reason = error instanceof Error &&
        error.message.startsWith('Hittade inte en entydig Åkarnet-kontroll:')
        ? 'not_found_or_ambiguous' : 'click_failed';
      trace('previous_month_control', reason);
      throw new Error('previous_month_control_failed');
    }
  }
  else {
    // selectHistoricalInterval verifies the exact requested start/end while
    // the Telerik dialog is open; the fields may be hidden after applying it.
    await selectHistoricalInterval(page, bounds);
    trace('interval_verified', 'verified');
  }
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

  trace('search_started');
  await clickVisibleControl(page, 'Sök körpass');
  trace('search_clicked');
  let verifiedEmptySearch = false;
  try {
    await page.waitForFunction(({ start, endExclusive }) => {
      const normalized = (document.body?.innerText ?? '')
        .replace(/\u00a0/g, ' ').replace(/\s+/g, ' ').toUpperCase();
      return normalized.includes(
        `SAMMANSTÄLLNING ${start} 00:00 - ${endExclusive} 00:00`
      );
    }, bounds, { timeout: 12000 });
  } catch {
    trace('summary_not_found');
    const response = await searchResponse;
    const visible = await page.locator('body').innerText().catch(() => '');
    trace('post_response', response?.ok() ? 'ok' : 'unverified');
    if (!response?.ok()) throw new Error('empty_search_no_response');
    trace('no_results_text', hasNoResultsMessage(visible) ? 'present' : 'missing');
    if (!hasNoResultsMessage(visible)) throw new Error('empty_search_not_visible');
    trace('other_period', hasAnotherReportPeriod(visible, bounds) ? 'found' : 'not_found');
    if (hasAnotherReportPeriod(visible, bounds)) throw new Error('empty_search_wrong_period');
    // The selected historical interval was already read back and verified
    // before search. A Telerik modal can hide its date inputs on completion;
    // never require two visible date fields here.
    const filtersVerified = await verifyResetSearchControls(page);
    const filterResult = filtersVerified === true ? 'verified' : filtersVerified === false ? 'unverified' : filtersVerified;
    trace('filter_detail', filterResult);
    trace('filters', filterResult === 'verified' ? 'verified' : 'unverified');
    if (filterResult !== 'verified') throw new Error('empty_search_filters_not_verified');
    trace('empty_verified');
    verifiedEmptySearch = true;
  }

  if (!verifiedEmptySearch) {
    trace('summary_found');
    const visible = await page.locator('body').innerText();
    if (!summaryHasExpectedPeriod(visible, bounds))
      throw new Error('Rapportperioden ändrades innan exporten. Export stoppad.');
  }
  // Excel is the durable evidence for an empty month. A no-results UI alone
  // must never complete the sync; we always export and validate the actual XLS.
  // Registered before click so the download event cannot be missed.
  const downloading = page.waitForEvent('download', { timeout: 60000 });
  trace('excel_export_started');
  await clickVisibleControl(page, 'Exportera till Excel');
  const file = await downloading;
  trace('excel_export_received');
  return file;
}

// Keep the original local pilot contract intact.
export async function exportPreviousMonth(page, bounds) {
  return exportMonth(page, bounds);
}
