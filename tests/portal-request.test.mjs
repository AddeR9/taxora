import test from 'node:test';
import assert from 'node:assert/strict';
import { portalRequest } from '../src/portalRequest.ts';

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
