import test from 'node:test';
import assert from 'node:assert/strict';
import { randomUUID, randomBytes } from 'node:crypto';
import { mkdtemp, readFile, rm } from 'node:fs/promises';
import path from 'node:path';
import { tmpdir } from 'node:os';
import { EncryptedAkarnetReportVault } from './encrypted-report-vault.mjs';

test('cloud Excel is encrypted on disk, tenant-bound, and validated on retrieval', async () => {
  const folder = await mkdtemp(path.join(tmpdir(), 'taxora-excel-test-'));
  const key = randomBytes(32).toString('base64');
  const org = randomUUID(), other = randomUUID(), run = randomUUID();
  const bytes = Buffer.from('fake-test-Excel-content-not-a-real-xls');
  try {
    const vault = new EncryptedAkarnetReportVault({folder,masterKeyBase64:key});
    const record = await vault.save(org,run,bytes,'.xls');
    assert.equal(record.bytes,bytes.length);
    assert.equal(record.sha256.length,64);
    const onDisk=await readFile(path.join(folder,org,run+'.encrypted'));
    assert.equal(onDisk.includes(bytes),false);
    assert.deepEqual((await vault.load(org,run)).bytes,bytes);
    assert.equal(await vault.load(other,run),null);
    await assert.rejects(new EncryptedAkarnetReportVault({
      folder,masterKeyBase64:randomBytes(32).toString('base64')
    }).load(org,run), /report_vault_corrupted/);
    await vault.revoke(org,run);
    assert.equal(await vault.load(org,run),null);
    await assert.rejects(vault.save(org,run,bytes,'.exe'),/invalid_artifact_size/);
  } finally { await rm(folder,{recursive:true,force:true}); }
});
