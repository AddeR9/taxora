// Cloud-only AES-256-GCM vault, isolated from local Windows session storage.
// Encryption key is supplied by the secret manager and NEVER written to disk.
import { createCipheriv, createDecipheriv, randomBytes } from 'node:crypto';
import { promises as fs } from 'node:fs';
import path from 'node:path';
import { validateAkarnetSession } from './session-identity.mjs';

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;
const validateOrg = id => {
  if (typeof id !== 'string' || !UUID.test(id)) throw new Error('invalid_scope');
  return id.toLowerCase();
};

export class EncryptedAkarnetSessionVault {
  #folder; #key;
  constructor({ folder, keyBase64 }) {
    const key = Buffer.from(keyBase64 ?? '', 'base64');
    if (key.length !== 32 || !path.isAbsolute(folder ?? ''))
      throw new Error('invalid_vault_configuration');
    this.#folder = folder;
    this.#key = key;
  }

  #filename(orgId) {
    return path.join(this.#folder, validateOrg(orgId) + '.state');
  }

  async has(orgId) {
    try { await fs.access(this.#filename(orgId)); return true; }
    catch (error) {
      if (error?.code === 'ENOENT') return false;
      throw new Error('session_vault_unavailable');
    }
  }

  async save(orgId, state) {
    const value = JSON.stringify(validateAkarnetSession(state));
    const iv = randomBytes(12);
    const cipher = createCipheriv('aes-256-gcm', this.#key, iv);
    cipher.setAAD(Buffer.from('Taxora:Akarnet:' + validateOrg(orgId), 'utf8'));
    const encrypted = Buffer.concat([cipher.update(value, 'utf8'), cipher.final()]);
    const payload = Buffer.concat([Buffer.from([1]), iv, cipher.getAuthTag(), encrypted]);
    await fs.mkdir(this.#folder, { recursive: true, mode: 0o700 });
    const temp = this.#filename(orgId) + '.' + randomBytes(8).toString('hex') + '.tmp';
    try {
      await fs.writeFile(temp, payload, { mode: 0o600, flag: 'wx' });
      await fs.rename(temp, this.#filename(orgId));
    } finally { await fs.rm(temp, { force: true }).catch(() => {}); }
  }

  async load(orgId) {
    let payload;
    try { payload = await fs.readFile(this.#filename(orgId)); }
    catch (error) {
      if (error?.code === 'ENOENT') return null;
      throw new Error('session_vault_unavailable');
    }
    try {
      if (payload.length < 30 || payload[0] !== 1)
        throw new Error('invalid_storage_state');
      const decipher = createDecipheriv('aes-256-gcm', this.#key, payload.subarray(1, 13));
      decipher.setAAD(Buffer.from('Taxora:Akarnet:' + validateOrg(orgId), 'utf8'));
      decipher.setAuthTag(payload.subarray(13, 29));
      const plaintext = Buffer.concat([decipher.update(payload.subarray(29)), decipher.final()]);
      try {
        return validateAkarnetSession(JSON.parse(plaintext.toString('utf8')));
      } finally { plaintext.fill(0); }
    } catch { throw new Error('session_vault_corrupted'); }
  }

  async revoke(orgId) { await fs.rm(this.#filename(orgId), { force: true }); }
}
