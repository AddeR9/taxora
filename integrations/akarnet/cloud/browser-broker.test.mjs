import test from 'node:test';
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { AkarnetBrowserBroker } from './browser-broker.mjs';

function fakeBroker({ grant = true, header = 'Inloggad som: owner@example.se',
  approved = true, now = () => 1000 } = {}) {
  const effects = { saved: [], launches: 0, closed: 0, typed: [] };
  const page = {
    url: () => 'https://akarnet.se/report', on: () => {}, goto: async () => {},
    screenshot: async () => Buffer.from('frame'),
    mouse: { click: async () => {} },
    keyboard: { insertText: async t => effects.typed.push(t), press: async () => {} },
    locator: () => ({ innerText: async () => header })
  };
  const broker = new AkarnetBrowserBroker({
    now,
    browserLauncher: async () => {
      effects.launches++;
      return { close: async () => { effects.closed++; },
        newContext: async () => ({
          route: async () => {}, newPage: async () => page,
          storageState: async () => ({ cookies: [], origins: [] })
        }) };
    },
    redeemGrant: async () => grant,
    confirmIdentity: async ({ authenticatedEmail }) =>
      approved && authenticatedEmail === 'owner@example.se',
    saveVerifiedSession: async value => { effects.saved.push(value); }
  });
  return { broker, effects };
}

test('unauthorized grant prevents browser launch', async () => {
  const { broker, effects } = fakeBroker({ grant: false });
  await assert.rejects(broker.start({
    organizationId: randomUUID(), userId: randomUUID(), grantToken: 'wrong'
  }), /grant_not_authorized/);
  assert.equal(effects.launches, 0);
});

test('scoped interactions, verified identity, and encrypted-vault handoff', async () => {
  const { broker, effects } = fakeBroker();
  const organizationId = randomUUID(), userId = randomUUID();
  const sessionId = await broker.start({ organizationId, userId, grantToken: 'trusted' });
  const scope = { sessionId, organizationId, userId };
  await assert.rejects(broker.screenshot({ ...scope, userId: randomUUID() }), /session_not_found/);
  await broker.type(scope, 'private-typing');
  assert.equal((await broker.screenshot(scope)).toString(), 'frame');
  assert.deepEqual(await broker.finish(scope), { status: 'connected' });
  assert.equal(effects.saved.length, 1);
  assert.equal(effects.saved[0].organizationId, organizationId);
  assert.equal(effects.closed, 1);
  await assert.rejects(broker.screenshot(scope), /session_not_found/);
});

test('ServiceNr alone is not proof of authenticated identity', async () => {
  const { broker, effects } = fakeBroker({ header: 'ServiceNr 12345' });
  const organizationId = randomUUID(), userId = randomUUID();
  const sessionId = await broker.start({ organizationId, userId, grantToken: 'trusted' });
  const scope = { sessionId, organizationId, userId };
  assert.deepEqual(await broker.finish(scope), { status: 'login_required' });
  assert.equal(effects.saved.length, 0);
  await broker.close(scope);
});

test('mismatched account closes browser without saving any session', async () => {
  const { broker, effects } = fakeBroker({ header: 'Inloggad som: different@example.se' });
  const organizationId = randomUUID(), userId = randomUUID();
  const sessionId = await broker.start({ organizationId, userId, grantToken: 'trusted' });
  await assert.rejects(broker.finish({ sessionId, organizationId, userId }),
    /identity_mismatch/);
  assert.equal(effects.saved.length, 0);
  assert.equal(effects.closed, 1);
});

test('one active browser per organization, restricted inputs, idle expiry', async () => {
  let now = 1000;
  const { broker } = fakeBroker({ now: () => now });
  const organizationId = randomUUID(), userId = randomUUID();
  const sessionId = await broker.start({ organizationId, userId, grantToken: 'trusted' });
  const scope = { sessionId, organizationId, userId };
  await assert.rejects(broker.start({
    organizationId, userId: randomUUID(), grantToken: 'trusted'
  }), /broker_busy/);
  await assert.rejects(broker.key(scope, 'Control+Shift+I'), /invalid_input/);
  await assert.rejects(broker.click(scope, { x: 9000, y: 25 }), /invalid_input/);
  now += 2 * 60_000;
  await assert.rejects(broker.screenshot(scope), /session_expired/);
  await broker.close(scope);
});
