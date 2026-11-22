import { randomBytes, scryptSync, timingSafeEqual } from 'node:crypto';
import { promises as fs } from 'node:fs';
import path from 'node:path';

// Use only the text that Åkarnet shows after login, not the username input field.
// Based on the observed "Inloggad som: name@example.com" header.
const authenticatedHeader = /Inloggad\s+som\s*:\s*([A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,})/gi;
const normalizedEmail = value => value.trim().toLowerCase();

export function extractAuthenticatedEmail(text) {
  if (typeof text !== 'string') return null;
  const found = new Set([...text.matchAll(authenticatedHeader)]
    .map(match => normalizedEmail(match[1])));
  // Reject zero or conflicting identities rather than guessing.
  return found.size === 1 ? [...found][0] : null;
}

function verifier(email, salt) {
  return scryptSync(email, Buffer.from(salt, 'hex'), 32);
}

function validateRecord(record) {
  if (!record || record.version !== 1 ||
      record.identityType !== 'akarnet_authenticated_header_email' ||
      typeof record.salt !== 'string' || !/^[a-f0-9]{32}$/.test(record.salt) ||
      typeof record.verifier !== 'string' || !/^[a-f0-9]{64}$/.test(record.verifier)) {
    throw new Error('Ogiltig lokal kontobindning. Stoppar hämtningen.');
  }
}

export async function matchOrCreateBinding(bindingPath, email) {
  const identity = extractAuthenticatedEmail(`Inloggad som: ${email}`);
  if (!identity || identity !== normalizedEmail(email)) {
    throw new Error('Ogiltig Åkarnet-identitet. Hämtning nekad.');
  }

  let record;
  try {
    record = JSON.parse(await fs.readFile(bindingPath, 'utf8'));
  } catch (error) {
    if (error.code !== 'ENOENT') throw error;
    const salt = randomBytes(16).toString('hex');
    const fresh = {
      version: 1,
      identityType: 'akarnet_authenticated_header_email',
      salt,
      verifier: verifier(identity, salt).toString('hex'),
      boundAt: new Date().toISOString()
    };
    await fs.mkdir(path.dirname(bindingPath), { recursive: true });
    try {
      await fs.writeFile(bindingPath, JSON.stringify(fresh, null, 2) + '\n', {
        flag: 'wx', mode: 0o600
      });
      return 'created';
    } catch (writeError) {
      if (writeError.code !== 'EEXIST') throw writeError;
      record = JSON.parse(await fs.readFile(bindingPath, 'utf8'));
    }
  }

  validateRecord(record);
  const actual = verifier(identity, record.salt);
  const saved = Buffer.from(record.verifier, 'hex');
  return timingSafeEqual(actual, saved) ? 'matched' : 'mismatch';
}
