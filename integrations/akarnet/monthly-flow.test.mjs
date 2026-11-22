import test from 'node:test';
import assert from 'node:assert/strict';
import { runInNewContext } from 'node:vm';
import { previousClosedMonth, summaryHasExpectedPeriod, hasNoResultsMessage,
  hasAnotherReportPeriod, exportPreviousMonth, exportMonth, boundsForMonth } from './monthly-flow.mjs';

test('selects the previous closed month in Swedish local time', () => {
  assert.deepEqual(previousClosedMonth(new Date('2026-11-20T14:00:00Z')), {
    period: '2026-10',
    start: '2026-10-01',
    endExclusive: '2026-11-01'
  });
});

test('handles the year boundary and Swedish local midnight correctly', () => {
  assert.deepEqual(previousClosedMonth(new Date('2027-01-01T00:10:00Z')), {
    period: '2026-12',
    start: '2026-12-01',
    endExclusive: '2027-01-01'
  });
  assert.equal(previousClosedMonth(new Date('2026-10-31T23:30:00Z')).period, '2026-10');
  assert.equal(previousClosedMonth(new Date('2026-10-31T22:30:00Z')).period, '2026-09');
});

test('matches only the intended exact report period', () => {
  const expected = previousClosedMonth(new Date('2026-11-20T14:00:00Z'));
  assert.equal(summaryHasExpectedPeriod(
    'SAMMANSTÄLLNING  2026-10-01 00:00 - 2026-11-01 00:00', expected), true);
  assert.equal(summaryHasExpectedPeriod(
    'SAMMANSTÄLLNING  2026-11-01 00:00 - 2026-12-01 00:00', expected), false);
  assert.equal(summaryHasExpectedPeriod('Inga träffar...', expected), false);
});


test('Åkarnet no-results is a valid empty response but not an arbitrary error', () => {
  assert.equal(hasNoResultsMessage('Inga träffar...'), true);
  assert.equal(hasNoResultsMessage('Resultat\nInga träffar...\n'), true);
  assert.equal(hasNoResultsMessage('Vi kunde inte ansluta till servern'), false);
  assert.equal(hasNoResultsMessage('SAMMANSTÄLLNING: 6 träffar'), false);
});

test('a different summary period must never validate a zero month', () => {
  const expected = previousClosedMonth(new Date('2026-11-22T08:00:00Z'));
  assert.equal(hasAnotherReportPeriod(
    'SAMMANSTÄLLNING 2026-09-01 00:00 - 2026-10-01 00:00 Inga träffar...', expected), true);
  assert.equal(hasAnotherReportPeriod(
    'SAMMANSTÄLLNING 2026-10-01 00:00 - 2026-11-01 00:00', expected), false);
});

// Mock a searched report page; no network, user data, passwords, or cookies.
function pageWithResults({ fresh = true, filtersClear = true, body = 'Inga träffar...' } = {}) {
  const clicks = [];
  let evaluations = 0;
  const page = {
    url: () => 'https://akarnet.se/UI/ReportsMenu.aspx',
    goto: async () => {},
    getByRole: (_role, {name}) => ({
      count: async () => 1,
      isVisible: async () => true,
      click: async () => { clicks.push(name); }
    }),
    getByText: name => ({
      count: async () => 1, isVisible: async () => true,
      click: async () => { clicks.push(name); }
    }),
    waitForResponse: async fn => {
      if (!fresh) return null;
      const response = {
        url: () => 'https://akarnet.se/UI/ReportsMenu.aspx',
        ok: () => true,
        request: () => ({ method: () => 'POST', resourceType: () => 'document' })
      };
      return fn(response) ? response : null;
    },
    waitForFunction: async () => { throw new Error('No summary for empty month'); },
    waitForEvent: async () => ({ suggestedFilename: () => 'Shifts.xls' }),
    locator: () => ({innerText: async () => body}),
    evaluate: async () => ++evaluations === 1 ? 'cleared' : filtersClear
  };
  return { page, clicks };
}

test('fresh no-results POST, unfiltered, correct preset still exports Excel evidence', async () => {
  const {page, clicks} = pageWithResults();
  const bounds = previousClosedMonth(new Date('2026-11-22T08:00:00Z'));
  const download = await exportPreviousMonth(page, bounds);
  assert.equal(download.suggestedFilename(), 'Shifts.xls');
  assert.deepEqual(clicks, ['Förra månaden', 'Sök körpass', 'Exportera till Excel']);
});

// Exercise the actual browser-side filter verification with a tiny fake DOM;
// this tests the optional ServiceNr branch, not a mocked verification result.
function pageWithServiceSelector(selected = null) {
  const {page, clicks} = pageWithResults();
  let evaluations = 0;
  const visible = { getBoundingClientRect: () => ({width: 100, height: 22}) };
  const radio = {...visible, labels: [{textContent: 'Allt'}], checked: true, name: 'scope'};
  const service = selected === null ? [] : [{
    ...visible,
    options: [{textContent: 'ServiceNr'}, {textContent: '1001'}],
    selectedOptions: [{textContent: selected}]
  }];
  page.evaluate = async fn => {
    if (++evaluations === 1) return 'cleared';
    return runInNewContext(`(${fn.toString()})()`, {
      document: {
        querySelectorAll: selector => selector === 'input[type="radio"]' ? [radio] :
          selector === 'input[type="checkbox"]' ? [] :
          selector === 'select' ? service : []
      },
      getComputedStyle: () => ({visibility: 'visible', display: 'block'})
    });
  };
  return {page, clicks};
}

test('header-only month can export without any ServiceNr selector', async () => {
  const {page, clicks} = pageWithServiceSelector();
  const bounds = previousClosedMonth(new Date('2026-11-22T08:00:00Z'));
  const download = await exportMonth(page, bounds);
  assert.equal(download.suggestedFilename(), 'Shifts.xls');
  assert.deepEqual(clicks, ['Förra månaden', 'Sök körpass', 'Exportera till Excel']);
});

test('existing ServiceNr selector with specific selected car still blocks empty-month claim', async () => {
  const {page, clicks} = pageWithServiceSelector('1001');
  const bounds = previousClosedMonth(new Date('2026-11-22T08:00:00Z'));
  await assert.rejects(() => exportMonth(page, bounds),
    /empty_search_filters_not_verified/);
  assert.deepEqual(clicks, ['Förra månaden', 'Sök körpass']);
});

test('existing ServiceNr selector on its default value still permits Excel export', async () => {
  const {page} = pageWithServiceSelector('ServiceNr');
  const bounds = previousClosedMonth(new Date('2026-11-22T08:00:00Z'));
  assert.equal((await exportMonth(page, bounds)).suggestedFilename(), 'Shifts.xls');
});

test('failure to clear a search field stops before period selection', async () => {
  const {page, clicks} = pageWithResults();
  page.evaluate = async () => 'not_cleared';
  const bounds = previousClosedMonth(new Date('2026-11-22T08:00:00Z'));
  await assert.rejects(() => exportMonth(page, bounds), /search_filters_not_cleared/);
  assert.deepEqual(clicks, []);
});

test('failed previous-month click reports exact phase without exposing browser error text', async () => {
  const { page, clicks } = pageWithResults();
  const original = page.getByRole;
  page.getByRole = (role, options) => options.name === 'Förra månaden'
    ? {
        count: async () => 1,
        isVisible: async () => true,
        click: async () => { throw new Error('Sensitive external page exception'); }
      }
    : original(role, options);
  const diagnostics = [];
  const bounds = previousClosedMonth(new Date('2026-11-22T08:00:00Z'));
  await assert.rejects(
    () => exportMonth(page, bounds, (step, result) => diagnostics.push([step, result])),
    /previous_month_control_failed/
  );
  assert.deepEqual(clicks, []);
  assert.deepEqual(diagnostics.filter(([step]) => step === 'previous_month_control'), [
    ['previous_month_control', 'selection_started'],
    ['previous_month_control', 'click_failed']
  ]);
  assert.equal(JSON.stringify(diagnostics).includes('Sensitive external'), false);
});

test('stale no-results text or active radio, checkbox or service filters cannot count as empty', async () => {
  const bounds = previousClosedMonth(new Date('2026-11-22T08:00:00Z'));
  await assert.rejects(() => exportPreviousMonth(pageWithResults({ fresh: false }).page, bounds),
    /empty_search_no_response/);
  await assert.rejects(() => exportPreviousMonth(pageWithResults({ filtersClear: false }).page, bounds),
    /empty_search_filters_not_verified/);
  await assert.rejects(() => exportPreviousMonth(pageWithResults({
    body: 'SAMMANSTÄLLNING 2026-09-01 00:00 - 2026-10-01 00:00 Inga träffar...'
  }).page, bounds), /empty_search_wrong_period/);
});


test('no-results text must appear before empty month can pass', async () => {
  const bounds = previousClosedMonth(new Date('2026-11-22T08:00:00Z'));
  await assert.rejects(() => exportPreviousMonth(pageWithResults({ body: 'Unexpected screen' }).page, bounds),
    /empty_search_not_visible/);
});

test('exact historic month bounds include leap February 2024', () => {
  assert.deepEqual(boundsForMonth('2024-02'), {
    period: '2024-02', start: '2024-02-01', endExclusive: '2024-03-01'
  });
  assert.deepEqual(boundsForMonth('2024-12'), {
    period: '2024-12', start: '2024-12-01', endExclusive: '2025-01-01'
  });
  assert.equal(boundsForMonth('2024-13'), null);
});

function historicalPage(fieldsPresent = true, telerik = false) {
  const clicks = [];
  const filled = new Map();
  const bounds = boundsForMonth('2024-03');
  let reads = 0;
  const page = {
    goto: async () => {},
    url: () => 'https://akarnet.se/UI/ReportsMenu.aspx',
    evaluate: async (_fn, dates) => dates?.start ? (telerik ? 'ready' : 'absent') : 'cleared',
    getByRole: (_role, {name}) => ({
      count: async () => 1,
      isVisible: async () => true,
      click: async () => clicks.push(name)
    }),
    getByText: () => ({ count: async () => 0 }),
    waitForResponse: () => Promise.resolve(null),
    waitForFunction: async () => {},
    waitForTimeout: async () => {},
    waitForEvent: async () => ({ suggestedFilename: () => 'export.xls' }),
    locator: what => what === 'input'
      ? {
        evaluateAll: async () => {
          reads += 1;
          const ready = typeof fieldsPresent === 'number'
            ? reads >= fieldsPresent : fieldsPresent;
          return ready
            ? [{index: 0, kind:'start', type:'text'}, {index: 1, kind:'end', type:'text'}] : [];
        },
        nth: index => ({
          fill: async value => filled.set(index, value),
          inputValue: async () => filled.get(index)
        })
      }
      : { innerText: async () =>
          `SAMMANSTÄLLNING ${bounds.start} 00:00 - ${bounds.endExclusive} 00:00` }
  };
  return { page, clicks, filled, bounds, getReads: () => reads };
}

test('historical Excel export uses exact Tidsintervall and verifies requested period', async () => {
  const {page, clicks, filled, bounds} = historicalPage();
  const download = await exportMonth(page, bounds);
  assert.equal(download.suggestedFilename(), 'export.xls');
  assert.deepEqual(clicks, ['Tidsintervall', 'Set time interval', 'Sök körpass', 'Exportera till Excel']);
  assert.equal(filled.get(0), '2024-03-01 00:00');
  assert.equal(filled.get(1), '2024-04-01 00:00');
});

test('historical date controls may appear after the interval is selected', async () => {
  const { page, bounds, getReads, filled } = historicalPage(3);
  const download = await exportMonth(page, bounds);
  assert.equal(download.suggestedFilename(), 'export.xls');
  assert.equal(getReads(), 3);
  assert.equal(filled.get(0), '2024-03-01 00:00');
  assert.equal(filled.get(1), '2024-04-01 00:00');
});

test('Telerik dialog applies the interval before searching', async () => {
  const { page, clicks, bounds } = historicalPage(true, true);
  const download = await exportMonth(page, bounds);
  assert.equal(download.suggestedFilename(), 'export.xls');
  assert.deepEqual(clicks, ['Tidsintervall', 'Set time interval', 'Sök körpass', 'Exportera till Excel']);
});

test('empty historical month exports Excel after verified date selection even when picker fields close', async () => {
  const { page, clicks, bounds } = historicalPage(true, true);
  page.waitForFunction = async () => { throw new Error('No summary for an empty month'); };
  page.waitForResponse = async fn => {
    const response = {
      url: () => 'https://akarnet.se/UI/ReportsMenu.aspx',
      ok: () => true,
      request: () => ({ method: () => 'POST', resourceType: () => 'document' })
    };
    return fn(response) ? response : null;
  };
  page.locator = what => ({ innerText: async () => 'Inga träffar...' });
  let evaluations = 0;
  page.evaluate = async (_fn, dates) => dates?.start ? 'ready' : (++evaluations === 1 ? 'cleared' : 'verified');
  const download = await exportMonth(page, bounds);
  assert.equal(download.suggestedFilename(), 'export.xls');
  assert.deepEqual(clicks, [
    'Tidsintervall', 'Set time interval', 'Sök körpass', 'Exportera till Excel'
  ]);
});

test('historical empty result is refused when report filters are active', async () => {
  const { page, bounds } = historicalPage(true, true);
  page.waitForFunction = async () => { throw new Error('No summary'); };
  page.waitForResponse = async fn => {
    const response = {
      url: () => 'https://akarnet.se/UI/ReportsMenu.aspx',
      ok: () => true,
      request: () => ({ method: () => 'POST', resourceType: () => 'document' })
    };
    return fn(response) ? response : null;
  };
  page.locator = () => ({ innerText: async () => 'Inga träffar...' });
  let evaluations = 0;
  page.evaluate = async (_fn, dates) => dates?.start ? 'ready' : (++evaluations === 1 ? 'cleared' : 'checkbox_filter_present');
  await assert.rejects(() => exportMonth(page, bounds), /empty_search_filters_not_verified/);
});

test('historical month fails closed when date controls cannot be identified', async () => {
  const {page, bounds} = historicalPage(false);
  await assert.rejects(() => exportMonth(page, bounds), /interval_controls_not_verified/);
});
