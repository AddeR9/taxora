// One-time onboarding grant for a future authenticated API -> browser broker.
// No credentials or cookies are part of this grant. Persist the record using an
// atomic compare-and-swap store before exposing an endpoint.
import { randomBytes, createHash, timingSafeEqual } from 'node:crypto';

const hash = token => createHash('sha256').update(token).digest('hex');
const validId = id => typeof id === 'string' &&
  /^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i.test(id);
const validHash = value => typeof value === 'string' && /^[0-9a-f]{64}$/.test(value);

export function createLoginGrant({ organizationId, userId, now = Date.now(), ttlMs = 300000 }) {
  if (!validId(organizationId) || !validId(userId) ||
      !Number.isSafeInteger(now) || ttlMs !== 300000) {
    throw new Error('invalid_grant_request');
  }
  const token = randomBytes(32).toString('base64url');
  return {
    token, // Return once to a privileged broker only; NEVER log or store this plaintext.
    record: Object.freeze({
      organizationId, userId, tokenHash: hash(token), status: 'pending',
      expiresAt: now + ttlMs, issuedAt: now
    })
  };
}

export function validateLoginGrant(record, token, {
  organizationId, userId, now = Date.now()
} = {}) {
  if (!record || !validId(organizationId) || !validId(userId) ||
      record.organizationId !== organizationId || record.userId !== userId ||
      record.status !== 'pending' || now >= record.expiresAt ||
      typeof token !== 'string' || !/^[A-Za-z0-9_-]{43}$/.test(token) ||
      !validHash(record.tokenHash)) return false;
  return timingSafeEqual(Buffer.from(hash(token), 'hex'),
    Buffer.from(record.tokenHash, 'hex'));
}

// Caller MUST store the new record with CAS expected status 'pending' to
// guarantee one-time redemption across multiple worker instances.
export function markLoginGrantConsumed(record, now = Date.now()) {
  if (!record || record.status !== 'pending' || now >= record.expiresAt)
    throw new Error('grant_expired_or_consumed');
  return Object.freeze({ ...record, status: 'consumed', consumedAt: now });
}
