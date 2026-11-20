import test from 'node:test';
import assert from 'node:assert/strict';
import { previousClosedMonth, summaryHasExpectedPeriod } from './monthly-flow.mjs';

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
