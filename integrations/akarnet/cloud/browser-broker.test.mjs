import test from 'node:test';
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { AkarnetBrowserBroker } from './browser-broker.mjs';

function fakeBroker({ grant = true, header = 'Inloggad som: owner@example.se',
  approved = true, alreadyLinked = false, now = () => 1000 } = {}) {
  const effects = { saved: [], launches: 0, closed: 0, typed: [], screenshotOptions: [], contexts: [] };
  const page = {
    url: () => 'https://akarnet.se/report', on: () => {}, goto: async () => {},
    screenshot: async options => { effects.screenshotOptions.push(options); return Buffer.from('frame'); },
    mouse: { click: async () => {} },
    keyboard: { type: async t => effects.typed.push(t),
      insertText: async t => effects.typed.push(t), press: async () => {} },
    locator: () => ({ innerText: async () => header })
  };
  const broker = new AkarnetBrowserBroker({
    now,
    browserLauncher: async () => {
      effects.launches++;
      return { close: async () => { effects.closed++; },
        newContext: async options => { effects.contexts.push(options); return {
          route: async () => {}, newPage: async () => page,
          storageState: async () => ({ cookies: [], origins: [] })
        }; } };
    },
    redeemGrant: async () => grant,
    confirmIdentity: async ({ authenticatedEmail }) => {
      if (alreadyLinked) throw new Error('account_already_linked');
      return approved && authenticatedEmail === 'owner@example.se';
    },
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
  assert.equal(effects.screenshotOptions[0].type, 'png');
  assert.equal(effects.screenshotOptions[0].scale, 'device');
  assert.deepEqual(await broker.finish(scope), { status: 'connected' });
  assert.equal(effects.saved.length, 1);
  assert.equal(effects.saved[0].organizationId, organizationId);
  assert.equal(effects.closed, 1);
  assert.deepEqual(await broker.finish(scope), { status: 'connected' });
  assert.equal(effects.saved.length, 1);
  await assert.rejects(broker.finish({ ...scope, userId: randomUUID() }), /session_not_found/);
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

test('exact trusted login host works, arbitrary external host and lookalikes stay blocked', async () => {
  const organizationId = randomUUID(), userId = randomUUID();
  let url = 'https://akarnet.se/';
  let routeHandler;
  let stored = false;
  const broker = new AkarnetBrowserBroker({
    browserLauncher: async () => ({
      close: async () => {},
      newContext: async () => ({
        route: async (_, cb) => { routeHandler = cb; },
        newPage: async () => ({
          url: () => url,
          on: () => {},
          goto: async () => {},
          screenshot: async () => Buffer.from('frame'),
          locator: () => ({innerText: async () => 'Inloggad som: owner@example.se'}),
          mouse: { click: async () => {} },
          keyboard: {type: async () => {}, insertText: async () => {}, press: async () => {}}
        }),
        storageState: async () => ({cookies: [], origins: []})
      })
    }),
    redeemGrant: async () => true,
    confirmIdentity: async () => true,
    saveVerifiedSession: async () => { stored = true; },
    allowedAuthHosts: ['semelb2cad.b2clogin.com']
  });
  const sessionId = await broker.start({ organizationId, userId, grantToken: 'trusted' });
  const scope = { sessionId, organizationId, userId };
  for (const [target, allowed] of [
    ['https://akarnet.se/', true],
    ['https://semelb2cad.b2clogin.com/signin', true],
    ['https://semelb2cad.b2clogin.com.evil.example/', false],
    ['http://semelb2cad.b2clogin.com/', false],
    ['https://attacker.example/', false]
  ]) {
    let actual = null;
    await routeHandler({
      request: () => ({url: () => target}),
      continue: async () => { actual = true; },
      abort: async () => { actual = false; }
    });
    assert.equal(actual, allowed, target);
  }
  url = 'https://semelb2cad.b2clogin.com/';
  assert.equal((await broker.screenshot(scope)).toString(), 'frame');
  assert.deepEqual(await broker.finish(scope), {status:'login_required'});
  assert.equal(stored, false, 'IdP content cannot prove Åkarnet identity');
  url = 'https://notallowed.example/';
  await assert.rejects(broker.screenshot(scope), /login_redirect_not_allowed/);
  await broker.close(scope);
});

test('mobile broker uses portrait viewport, real touch taps and bounded scroll', async () => {
  const org = randomUUID(), user = randomUUID();
  const calls = { taps: [], wheels: [], contexts: [] };
  const broker = new AkarnetBrowserBroker({
    redeemGrant: async () => true,
    confirmIdentity: async () => true,
    saveVerifiedSession: async () => {},
    browserLauncher: async () => ({
      close: async () => {},
      newContext: async options => {
        calls.contexts.push(options);
        return {
          route: async () => {},
          newPage: async () => ({
            url: () => 'https://akarnet.se/',
            goto: async () => {},
            on: () => {},
            mouse: { click: async () => { throw new Error('should_use_touch'); },
              wheel: async (x, y) => calls.wheels.push([x, y]) },
            touchscreen: { tap: async (x, y) => calls.taps.push([x, y]) },
            screenshot: async () => Buffer.from('portrait-frame')
          })
        };
      }
    })
  });
  await assert.rejects(broker.start({
    organizationId: org, userId: user, device: 'unknown'
  }), /invalid_viewport/);
  const sessionId = await broker.start({
    organizationId: org, userId: user, device: 'mobile'
  });
  const scope = { sessionId, organizationId: org, userId: user };
  assert.deepEqual(calls.contexts[0].viewport, {width:390,height:844});
  assert.equal(calls.contexts[0].isMobile, true);
  assert.equal(calls.contexts[0].hasTouch, true);
  assert.equal(calls.contexts[0].deviceScaleFactor, 2);
  await broker.click(scope, {x:389,y:843});
  assert.deepEqual(calls.taps, [[389,843]]);
  await assert.rejects(broker.click(scope, {x:390,y:10}), /invalid_input/);
  await assert.rejects(broker.click(scope, {x:10,y:844}), /invalid_input/);
  await broker.scroll(scope, 250);
  assert.deepEqual(calls.wheels, [[0,250]]);
  await assert.rejects(broker.scroll(scope, 1400), /invalid_input/);
  await broker.close(scope);
});

test('automatic verification does not extend idle expiry and viewport is bounded', async () => {
  let now = 1000;
  const { broker, effects } = fakeBroker({ header: 'Sign in', now: () => now });
  const organizationId = randomUUID(), userId = randomUUID();
  const sessionId = await broker.start({ organizationId, userId, device: 'mobile', width: 412, height: 2000 });
  const scope = { sessionId, organizationId, userId };
  assert.deepEqual(effects.contexts[0].viewport, { width: 412, height: 844 });
  now += 60_000;
  assert.deepEqual(await broker.finish(scope), { status: 'login_required' });
  now += 60_000;
  await assert.rejects(broker.finish(scope), /session_expired/);
  assert.equal(effects.saved.length, 0);
  await broker.close(scope);
});

test('a fresh authorized start replaces the same user abandoned browser', async () => {
  const { broker, effects } = fakeBroker({ header: 'Sign in' });
  const organizationId = randomUUID(), userId = randomUUID();
  const first = await broker.start({ organizationId, userId, device: 'mobile' });
  const second = await broker.start({ organizationId, userId, device: 'mobile', width: 412 });
  assert.notEqual(first, second);
  assert.equal(effects.closed, 1);
  await assert.rejects(broker.screenshot({ sessionId: first, organizationId, userId }), /session_not_found/);
  await assert.rejects(broker.start({ organizationId, userId: randomUUID() }), /broker_busy/);
  assert.equal((await broker.screenshot({ sessionId: second, organizationId, userId })).toString(), 'frame');
  await broker.closeAll();
});

test('already linked identity closes the browser and never persists the session', async () => {
  const { broker, effects } = fakeBroker({ alreadyLinked: true });
  const organizationId = randomUUID(), userId = randomUUID();
  const sessionId = await broker.start({ organizationId, userId });
  await assert.rejects(broker.finish({ sessionId, organizationId, userId }), /account_already_linked/);
  assert.equal(effects.saved.length, 0);
  assert.equal(effects.closed, 1);
});
