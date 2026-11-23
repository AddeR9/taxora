import { createHmac, timingSafeEqual } from 'node:crypto';
import { extractAuthenticatedEmail } from '../identity.mjs';

const allowedHost = host => host === 'akarnet.se' || host.endsWith('.akarnet.se');

export function validateAkarnetSession(state) {
  if (!state || typeof state !== 'object' || Array.isArray(state) ||
      !Array.isArray(state.cookies) || !Array.isArray(state.origins) ||
      Buffer.byteLength(JSON.stringify(state), 'utf8') > 512 * 1024) {
    throw new Error('invalid_storage_state');
  }
  for (const cookie of state.cookies) {
    if (!cookie || typeof cookie.domain !== 'string' ||
        !allowedHost(cookie.domain.replace(/^\./, '').toLowerCase())) {
      throw new Error('invalid_storage_state');
    }
  }
  for (const origin of state.origins) {
    let url;
    try { url = new URL(origin.origin); } catch { throw new Error('invalid_storage_state'); }
    if (url.protocol !== 'https:' || !allowedHost(url.hostname) ||
        url.pathname !== '/' || url.search || url.hash)
      throw new Error('invalid_storage_state');
  }
  return state;
}

// Match the server-owned, org-bound fingerprint. Never trust an email
// or account ID submitted by the public browser as authoritative.
export function identityMatchesHeader(pageText, expectedFingerprint, hmacKey) {
  if (typeof hmacKey !== 'string' || Buffer.byteLength(hmacKey, 'utf8') < 32 ||
      !/^[a-f0-9]{64}$/.test(expectedFingerprint ?? '')) {
    throw new Error('identity_configuration_missing');
  }
  const email = extractAuthenticatedEmail(pageText);
  if (!email) return false;
  const actual = createHmac('sha256', hmacKey)
    .update('akarnet:' + email).digest();
  return timingSafeEqual(actual, Buffer.from(expectedFingerprint, 'hex'));
}
