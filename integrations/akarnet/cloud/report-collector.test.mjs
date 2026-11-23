import test from 'node:test';
import assert from 'node:assert/strict';
import {randomUUID} from 'node:crypto';
import {createAkarnetCloudCollector} from './report-collector.mjs';
import {previousClosedMonth} from '../monthly-flow.mjs';
const closed = previousClosedMonth().period;
const future = (() => { const [y,m]=closed.split('-').map(Number); return new Date(Date.UTC(y,m+1,1)).toISOString().slice(0,7); })();

test('cloud collection rejects invalid/future periods without browser access', async () => {
  const org=randomUUID(),user=randomUUID(),run=randomUUID();
  let launches=0, events=[];
  const collector=createAkarnetCloudCollector({
    sessionVault:{load:async()=>null},
    reportVault:{},
    verifyIdentity:async()=>false,
    updateRun:async event=>{events.push(event);return true;},
    browserLauncher:async()=>{launches++;throw Error('should not launch');}
  });
  await assert.rejects(collector.collect({organizationId:org,userId:user,runId:run,period:'2026-13'}),/invalid_input/);
  await assert.rejects(collector.collect({organizationId:org,userId:user,runId:run,period:future}),/invalid_period/);
  assert.equal(launches,0);
  assert.equal(events.length,0);
});

test('missing encrypted Åkarnet session reports reconnect need, never starts browser', async()=>{
  const events=[];
  const collector=createAkarnetCloudCollector({
    sessionVault:{load:async()=>null},
    reportVault:{},
    verifyIdentity:async()=>false,
    updateRun:async event=>{events.push(event);return true;},
    browserLauncher:async()=>{throw Error('unexpected browser launch');}
  });
  await collector.collect({organizationId:randomUUID(),userId:randomUUID(),
    runId:randomUUID(),period:closed});
  assert.equal(events.length,1);
  assert.equal(events[0].status,'failed');
  assert.equal(events[0].code,'session_expired');
  assert.equal(events[0].email,undefined);
});

test('mismatched account is denied before any report export or storage',async()=>{
  let navigations=0,saved=0,events=[];
  const collector=createAkarnetCloudCollector({
    sessionVault:{load:async()=>({cookies:[],origins:[]})},
    reportVault:{save:async()=>{saved++;}},
    verifyIdentity:async()=>false,
    updateRun:async event=>{events.push(event);return true;},
    browserLauncher:async()=>({
      close:async()=>{},
      newContext:async()=>({
        route:async()=>{},
        newPage:async()=>({
          goto:async()=>{navigations++;},
          url:()=> 'https://akarnet.se/',
          waitForFunction:async()=>{},
          locator:()=>({innerText:async()=> 'Inloggad som: other@example.se'})
        })
      })
    })
  });
  await collector.collect({organizationId:randomUUID(),userId:randomUUID(),
    runId:randomUUID(),period:closed});
  assert.equal(navigations,1,'only the identity page was opened');
  assert.equal(saved,0,'report never stored');
  assert.equal(events[0].status,'failed');
  assert.equal(events[0].code,'session_expired_or_account_mismatch');
});
