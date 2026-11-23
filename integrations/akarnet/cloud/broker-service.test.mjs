import test from 'node:test';
import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import { randomUUID } from 'node:crypto';
import { once } from 'node:events';
import { createWorkerHandler } from './broker-service.mjs';

test('private worker requires secret for every action and never echoes typed input', async () => {
  const secret = 'secret-internal-taxora-broker-32-bytes-long';
  const org = randomUUID(), user = randomUUID(), grantId = randomUUID();
  const sessionId = 'a'.repeat(43);
  let typed;
  const broker = {
    start: async scope => { assert.equal(scope.grantId, grantId); return sessionId; },
    screenshot: async scope => {
      assert.equal(scope.organizationId, org);
      return Buffer.from([0xff, 0xd8, 0xff, 0xd9]);
    },
    type: async (_, text) => { typed = text; },
    click: async () => {}, key: async () => {},
    finish: async () => ({ status: 'connected' }), close: async () => true
  };
  const server = createServer(createWorkerHandler({
    broker, secret, hasSession: async () => true
  }));
  server.listen(0, '127.0.0.1');
  await once(server, 'listening');
  const base = 'http://127.0.0.1:' + server.address().port;
  try {
    const unauth = await fetch(base + '/v1/sessions/status?organizationId=' + org);
    assert.equal(unauth.status, 401);
    const headers = { 'X-Taxora-Worker-Key': secret, 'Content-Type': 'application/json' };
    const start = await fetch(base + '/v1/sessions', { method: 'POST', headers,
      body: JSON.stringify({ organizationId: org, userId: user,
        grantId, grantToken: 'b'.repeat(43) }) });
    assert.equal(start.status, 201);
    assert.equal((await start.json()).sessionId, sessionId);
    const shot = await fetch(base + '/v1/sessions/' + sessionId + '/screenshot?' +
      new URLSearchParams({ organizationId: org, userId: user }), { headers });
    assert.equal(shot.status, 200);
    assert.equal(shot.headers.get('cache-control'), 'no-store, private');
    assert.equal(shot.headers.get('content-type'), 'image/jpeg');
    const action = await fetch(base + '/v1/sessions/' + sessionId + '/action', {
      method: 'POST', headers,
      body: JSON.stringify({ organizationId: org, userId: user,
        kind: 'type', text: 'do-not-log-password' }) });
    assert.equal(action.status, 200);
    assert.deepEqual(await action.json(), { ok: true });
    assert.equal(typed, 'do-not-log-password');
  } finally {
    server.close();
    await once(server, 'close');
  }
});

test('month collection dispatch and raw XLS retrieval require private worker secret', async () => {
  const secret = 'railway-test-worker-secret-strong-and-distinct';
  const organizationId=randomUUID(), userId=randomUUID(), runId=randomUUID();
  const observed=[];
  const report=Buffer.from('test-XLS-bytes');
  const handler=createWorkerHandler({
    secret,
    broker:{},
    hasSession:async()=>true,
    collector:{collect:async input=>{observed.push(input);}},
    reports:{load:async (org,run)=>{
      assert.equal(org,organizationId);
      assert.equal(run,runId);
      return {bytes:report,extension:'.xls'};
    }}
  });
  const server=createServer(handler);
  server.listen(0,'127.0.0.1');
  await once(server,'listening');
  const base='http://127.0.0.1:'+server.address().port;
  try {
    const request={
      method:'POST',headers:{
        'X-Taxora-Worker-Key':secret,'Content-Type':'application/json'},
      body:JSON.stringify({organizationId,userId,runId,period:'2026-10'})
    };
    const denied=await fetch(base+'/v1/collection',{
      ...request,headers:{'Content-Type':'application/json'}});
    assert.equal(denied.status,401);
    const accepted=await fetch(base+'/v1/collection',request);
    assert.equal(accepted.status,202);
    await new Promise(setImmediate);
    assert.equal(observed[0].period,'2026-10');
    const invalid=await fetch(base+'/v1/collection',{
      ...request,body:JSON.stringify({organizationId,userId,runId,period:'2026-13'})});
    assert.equal(invalid.status,400);
    const data=await fetch(base+'/v1/reports/'+organizationId+'/'+runId,{
      headers:{'X-Taxora-Worker-Key':secret}});
    assert.equal(data.status,200);
    assert.equal(data.headers.get('cache-control'),'no-store, private');
    assert.deepEqual(Buffer.from(await data.arrayBuffer()),report);
  } finally {
    server.close();
    await once(server,'close');
  }
});
