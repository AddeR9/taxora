import test from 'node:test';
import assert from 'node:assert/strict';
import { validPeriod, isAkarnetUrl, allowedExtension } from './file-utils.mjs';

test('accepts only a year-month, never a filesystem path', () => {
  assert.equal(validPeriod('2026-10'), true);
  for (const input of ['2026-00', '2026-13', '../2026-10', '2026-10/..', '2026-10\\foo']) {
    assert.equal(validPeriod(input), false);
  }
});

test('allowlist trusts only Åkarnets HTTPS origin', () => {
  assert.equal(isAkarnetUrl('https://akarnet.se/UI/ReportsMenu.aspx'), true);
  assert.equal(isAkarnetUrl('https://sub.akarnet.se/report'), true);
  assert.equal(isAkarnetUrl('https://evil-akarnet.se/report'), false);
  assert.equal(isAkarnetUrl('http://akarnet.se/'), false);
  assert.equal(isAkarnetUrl('https://akarnet.se.evil.test/'), false);
});

test('reports only: reject runnable and unknown downloads', () => {
  assert.equal(allowedExtension('rapport.PDF'), '.pdf');
  assert.equal(allowedExtension('underlag.sie4'), '.sie4');
  assert.equal(allowedExtension('../../start.exe'), null);
  assert.equal(allowedExtension('invoice.xlsm'), null);
});
