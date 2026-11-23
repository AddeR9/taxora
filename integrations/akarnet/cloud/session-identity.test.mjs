import test from 'node:test';
import assert from 'node:assert/strict';
import { createHmac } from 'node:crypto';
import { validateAkarnetSession, identityMatchesHeader } from './session-identity.mjs';

const key = 'a-secure-test-key-longer-than-thirty-two-bytes';
const fingerprint = email => createHmac('sha256', key)
  .update('akarnet:' + email).digest('hex');
const valid = { cookies: [{ domain: '.akarnet.se', name: 'test', value: 'test' }],
  origins: [{ origin: 'https://akarnet.se', localStorage: [] }] };

test('only Åkarnet cookie and HTTPS origins are accepted', () => {
  assert.deepEqual(validateAkarnetSession(valid), valid);
  assert.throws(() => validateAkarnetSession({ ...valid,
    cookies: [{ domain: '.attacker-akarnet.se' }] }), /invalid_storage_state/);
  assert.throws(() => validateAkarnetSession({ ...valid,
    origins: [{ origin: 'http://akarnet.se' }] }), /invalid_storage_state/);
  assert.throws(() => validateAkarnetSession({ ...valid,
    origins: [{ origin: 'https://example.org' }] }), /invalid_storage_state/);
});

test('verified Åkarnet header identity matches server HMAC, never ServiceNr', () => {
  const email = 'owner@example.se';
  assert.equal(identityMatchesHeader('Inloggad som: OWNER@EXAMPLE.SE', fingerprint(email), key), true);
  assert.equal(identityMatchesHeader('Inloggad som: other@example.se', fingerprint(email), key), false);
  assert.equal(identityMatchesHeader('ServiceNr 12345', fingerprint(email), key), false);
  assert.equal(identityMatchesHeader('Inloggad som: owner@example.se Inloggad som: other@example.se',
    fingerprint(email), key), false);
  assert.throws(() => identityMatchesHeader('Inloggad som: owner@example.se',
    fingerprint(email), 'short'), /identity_configuration_missing/);
});
