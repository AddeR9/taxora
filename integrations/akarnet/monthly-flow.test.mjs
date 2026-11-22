import test from 'node:test';
import assert from 'node:assert/strict';
import { previousClosedMonth, summaryHasExpectedPeriod, hasNoResultsMessage,
  hasAnotherReportPeriod, exportPreviousMonth } from './monthly-flow.mjs';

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
    locator: () => ({innerText: async () => body}),
    evaluate: async () => filtersClear
  };
  return { page, clicks };
}

test('fresh no-results POST, unfiltered, correct preset means verified empty with no file', async () => {
  const {page, clicks} = pageWithResults();
  const bounds = previousClosedMonth(new Date('2026-11-22T08:00:00Z'));
  assert.equal(await exportPreviousMonth(page, bounds), null);
  assert.deepEqual(clicks, ['Förra månaden', 'Sök körpass']);
});

test('stale no-results text or extra filters cannot silently count as empty', async () => {
  const bounds = previousClosedMonth(new Date('2026-11-22T08:00:00Z'));
  await assert.rejects(() => exportPreviousMonth(pageWithResults({ fresh: false }).page, bounds),
    /Tom period sparas inte/);
  await assert.rejects(() => exportPreviousMonth(pageWithResults({ filtersClear: false }).page, bounds),
    /Tom period sparas inte/);
  await assert.rejects(() => exportPreviousMonth(pageWithResults({
    body: 'SAMMANSTÄLLNING 2026-09-01 00:00 - 2026-10-01 00:00 Inga träffar...'
  }).page, bounds), /Tom period sparas inte/);
});
