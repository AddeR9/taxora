import test from 'node:test';
import assert from 'node:assert/strict';
import { randomBytes, randomUUID } from 'node:crypto';
import { mkdtemp, readFile, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { EncryptedAkarnetSessionVault } from './encrypted-session-vault.mjs';

test('encrypted at rest, scoped per organization, persistent across instances', async () => {
  const dir = await mkdtemp(path.join(tmpdir(), 'taxora-vault-'));
  const keyBase64 = randomBytes(32).toString('base64');
  const org = randomUUID(), other = randomUUID();
  const session = { cookies: [{ name: 'session', value: 'private-cookie-value', domain: '.akarnet.se' }],
    origins: [] };
  try {
    const v1 = new EncryptedAkarnetSessionVault({ folder: dir, keyBase64 });
    await v1.save(org, session);
    assert.equal(await v1.has(other), false);
    const raw = await readFile(path.join(dir, org + '.state'));
    assert.equal(raw.includes(Buffer.from('private-cookie-value')), false);
    const v2 = new EncryptedAkarnetSessionVault({ folder: dir, keyBase64 });
    assert.deepEqual(await v2.load(org), session);
    assert.equal(await v2.load(other), null);
    const wrongKey = new EncryptedAkarnetSessionVault({
      folder: dir, keyBase64: randomBytes(32).toString('base64')
    });
    await assert.rejects(wrongKey.load(org), /session_vault_corrupted/);
    await v1.revoke(org);
    assert.equal(await v2.has(org), false);
    await assert.rejects(v1.save(org, { cookies: [{domain:'evil.com'}], origins:[] }),
      /invalid_storage_state/);
  } finally { await rm(dir, { recursive: true, force: true }); }
});
