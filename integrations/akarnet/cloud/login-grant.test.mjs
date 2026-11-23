import test from 'node:test';
import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';
import { createLoginGrant, validateLoginGrant, markLoginGrantConsumed } from './login-grant.mjs';

test('grants are short lived, org/user scoped, and only hashes are persisted', () => {
  const org = randomUUID(), user = randomUUID(), now = 1_700_000_000_000;
  const { token, record } = createLoginGrant({ organizationId: org, userId: user, now });
  assert.equal(record.tokenHash.length, 64);
  assert.equal(JSON.stringify(record).includes(token), false);
  assert.equal(validateLoginGrant(record, token, {organizationId:org,userId:user,now}), true);
  assert.equal(validateLoginGrant(record, token, {organizationId:randomUUID(),userId:user,now}), false);
  assert.equal(validateLoginGrant(record, token, {organizationId:org,userId:randomUUID(),now}), false);
  assert.equal(validateLoginGrant(record, 'wrong', {organizationId:org,userId:user,now}), false);
  assert.equal(validateLoginGrant(record, token, {organizationId:org,userId:user,now:now+300000}), false);
  const used = markLoginGrantConsumed(record, now+1000);
  assert.equal(validateLoginGrant(used, token, {organizationId:org,userId:user,now:now+1001}), false);
  assert.throws(() => markLoginGrantConsumed(used, now+1002), /grant_expired_or_consumed/);
});
test('invalid user and org ids cannot issue a grant', () => {
  assert.throws(() => createLoginGrant({ organizationId:'bad', userId:randomUUID() }),
    /invalid_grant_request/);
});
