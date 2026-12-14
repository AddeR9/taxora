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

test('upload feedback follows real processing rather than a timer',async()=>{
  const {getUploadFeedback}=await import('../src/features/documents/uploadFeedback.ts');
  const idle={progress:null,processing:0,pendingBanks:0,receipt:'',hasError:false};
  assert.equal(getUploadFeedback(idle),null);
  assert.deepEqual(getUploadFeedback({...idle,progress:{completed:0,total:3}}),
    {tone:'working',title:'Bearbetar dina underlag',detail:'Fil 1 av 3'});
  assert.equal(getUploadFeedback({...idle,progress:{completed:3,total:3}}).detail,'Uppdaterar din översikt.');
  assert.equal(getUploadFeedback({...idle,processing:1,receipt:'1 underlag sparat.'}).tone,'working');
  assert.equal(getUploadFeedback({...idle,pendingBanks:1,receipt:'1 underlag sparat.'}).tone,'neutral');
  assert.equal(getUploadFeedback({...idle,receipt:'1 underlag sparat.',hasError:true}).tone,'neutral');
  assert.equal(getUploadFeedback({...idle,receipt:'1 underlag sparat.',needsReview:true}).tone,'neutral');
  assert.equal(getUploadFeedback({...idle,intakePending:1}).title,'Underlag mottagna');
  assert.equal(getUploadFeedback({...idle,receipt:'1 underlag sparat.'}).tone,'received');
  assert.equal(getUploadFeedback({...idle,hasError:true}),null);
});
test('upload status is released after request completion even on failure',async()=>{
  const {readFile}=await import('node:fs/promises');
  const monthly=await readFile(new URL('../src/features/customer-portal/MonthlyReports.tsx',import.meta.url),'utf8');
  const upload=await readFile(new URL('../src/features/documents/AccountingDocuments.tsx',import.meta.url),'utf8');
  assert.match(monthly,/setUploadProgress\(\{completed:0,total:files.length\}\)/);
  assert.match(monthly,/finally \{setUploadProgress\(null\);setIntakeRefresh\(n=>n\+1\);\}/);
  assert.match(upload,/aria-busy=\{!!uploadProgress\}/);
  assert.match(upload,/feedback.tone==='working'/);
});
