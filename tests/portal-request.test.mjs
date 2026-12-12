import test from 'node:test';
import assert from 'node:assert/strict';
import { portalRequest } from '../src/features/customer-portal/portalRequest.ts';

test('empty reports resolve without waiting for optional requests', async () => {
  const controller = new AbortController();
  const optional = portalRequest(() => new Promise(()=>{}), controller.signal);
  const rejected = assert.rejects(optional, /cancelled/);
  assert.deepEqual(await portalRequest(async()=>[]), []);
  controller.abort();
  await rejected;
});
test('stalled request times out even if it ignores abort', async () => {
  let signal;
  await assert.rejects(portalRequest(s=>{signal=s;return new Promise(()=>{});}, undefined, 10), /timed out/);
  assert.equal(signal.aborted,true);
});
test('retry can succeed after failure', async () => {
  await assert.rejects(portalRequest(async()=>{throw new Error('offline');}), /offline/);
  assert.deepEqual(await portalRequest(async()=>['report']), ['report']);
});
test('cleanup cancels in-flight request', async () => {
  const controller = new AbortController();
  const pending = portalRequest(()=>new Promise(()=>{}), controller.signal);
  controller.abort();
  await assert.rejects(pending, /cancelled/);
});

// Regression guard for the composition: the upload workspace is mounted without a
// reports-loading conditional; the reports-only guard occurs after DocumentUpload.
test('upload workspace is independent of report and document list loading', async () => {
  const {readFile}=await import('node:fs/promises');
  const portal=await readFile(new URL('../src/features/customer-portal/Portal.tsx',import.meta.url),'utf8');
  const monthly=await readFile(new URL('../src/features/customer-portal/MonthlyReports.tsx',import.meta.url),'utf8');
  assert.match(portal,/<div className="taxora-dashboard-grid">\s*<MonthlyReports/);
  assert.match(monthly,/const \[busy, setBusy\] = useState\(false\)/);
  assert.match(monthly,/const locked = useRef\(false\)/);
  assert.ok(monthly.indexOf('<DocumentUpload') < monthly.indexOf('{reportsLoading ?'));
  assert.match(monthly,/generation===revision.current && !locked.current/);
});
