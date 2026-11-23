// Encrypted, organization-scoped staging report archive on persistent worker
// volume. Raw Excel bytes are NEVER written to durable plaintext storage.
import { createCipheriv, createDecipheriv, hkdfSync, randomBytes, createHash } from 'node:crypto';
import { promises as fs } from 'node:fs';
import path from 'node:path';

const uuid = x => typeof x === 'string' &&
  /^[a-f0-9]{8}-[a-f0-9]{4}-[1-8][a-f0-9]{3}-[89ab][a-f0-9]{3}-[a-f0-9]{12}$/i.test(x);
const verify = x => { if (!uuid(x)) throw new Error('invalid_scope'); return x.toLowerCase(); };
const maxBytes = 50 * 1024 * 1024;
export class EncryptedAkarnetReportVault {
  #dir; #key;
  constructor({ folder, masterKeyBase64 }) {
    const master = Buffer.from(masterKeyBase64 || '', 'base64');
    if (!path.isAbsolute(folder || '') || master.length !== 32)
      throw new Error('report_vault_unavailable');
    this.#dir = folder;
    this.#key = Buffer.from(hkdfSync('sha256', master, Buffer.from('Taxora v1'),
      Buffer.from('Akarnet XLS storage encryption'), 32));
  }
  #name(org, run) { return path.join(this.#dir, verify(org), verify(run) + '.encrypted'); }
  async save(org, run, bytes, ext) {
    if (!Buffer.isBuffer(bytes) || bytes.length <= 0 || bytes.length > maxBytes ||
      !['.xls','.xlsx'].includes(ext)) throw new Error('invalid_artifact_size');
    const plaintextHash = createHash('sha256').update(bytes).digest('hex');
    const iv = randomBytes(12);
    const cipher = createCipheriv('aes-256-gcm', this.#key, iv);
    cipher.setAAD(Buffer.from('akarnet-report:' + verify(org) + ':' + verify(run)));
    const encrypted = Buffer.concat([cipher.update(bytes), cipher.final()]);
    const payload = Buffer.concat([Buffer.from([1]), iv, cipher.getAuthTag(),
      Buffer.from(ext === '.xls' ? [1] : [2]), encrypted]);
    const target = this.#name(org,run);
    const dir = path.dirname(target);
    await fs.mkdir(dir,{recursive:true,mode:0o700});
    const temp = target + '.' + randomBytes(8).toString('hex') + '.tmp';
    try {
      await fs.writeFile(temp, payload, {mode:0o600,flag:'wx'});
      await fs.rename(temp,target);
    } finally { await fs.rm(temp,{force:true}).catch(()=>{}); }
    return { sha256: plaintextHash, bytes: bytes.length, extension: ext };
  }
  async load(org, run) {
    let payload;
    try { payload = await fs.readFile(this.#name(org,run)); }
    catch (e) { if(e?.code === 'ENOENT') return null; throw new Error('report_vault_unavailable'); }
    try {
      if (payload.length < 31 || payload[0] !== 1 || ![1,2].includes(payload[29]))
        throw new Error('invalid_artifact_format');
      const iv=payload.subarray(1,13), tag=payload.subarray(13,29);
      const decrypt=createDecipheriv('aes-256-gcm',this.#key,iv);
      decrypt.setAAD(Buffer.from('akarnet-report:' + verify(org) + ':' + verify(run)));
      decrypt.setAuthTag(tag);
      const bytes=Buffer.concat([decrypt.update(payload.subarray(30)),decrypt.final()]);
      if(bytes.length<=0 || bytes.length>maxBytes) throw new Error('invalid_artifact_size');
      return {bytes,extension:payload[29]===1?'.xls':'.xlsx'};
    } catch { throw new Error('report_vault_corrupted'); }
  }
  async revoke(org,run) { await fs.rm(this.#name(org,run),{force:true}); }
}
