import test from 'node:test';
import assert from 'node:assert/strict';
import { mkdtemp, readFile, rm, writeFile } from 'node:fs/promises';
import os from 'node:os';
import path from 'node:path';
import { extractAuthenticatedEmail, matchOrCreateBinding } from './identity.mjs';

test('reads only Åkarnet login banner, not report rows or email inputs', () => {
  assert.equal(extractAuthenticatedEmail(
    'Åkarnet  Inloggad som: Företag.Example+1@EXAMPLE.SE  🇸🇪\nKörpassrapport'
  ), 'företag.example+1@example.se');
  assert.equal(extractAuthenticatedEmail('E-postadress: annan@example.se'), null);
  assert.equal(extractAuthenticatedEmail('Inloggad som: a@example.se\nInloggad som: b@example.se'), null);
  assert.equal(extractAuthenticatedEmail('Inloggad som: saknar-at-tecken'), null);
});

test('first account binds, same account matches, different account is rejected', async () => {
  const dir = await mkdtemp(path.join(os.tmpdir(), 'taxora-akarnet-'));
  const file = path.join(dir, 'binding.json');
  try {
    assert.equal(await matchOrCreateBinding(file, 'TAXI@example.se'), 'created');
    assert.equal(await matchOrCreateBinding(file, 'taxi@example.se'), 'matched');
    assert.equal(await matchOrCreateBinding(file, 'annan@example.se'), 'mismatch');
    const stored = await readFile(file, 'utf8');
    assert.equal(stored.includes('taxi@example.se'), false);
    assert.equal(stored.includes('annan@example.se'), false);
    assert.equal(JSON.parse(stored).identityType, 'akarnet_authenticated_header_email');
  } finally {
    await rm(dir, { recursive: true, force: true });
  }
});

test('invalid binding file fails closed and is not overwritten', async () => {
  const dir = await mkdtemp(path.join(os.tmpdir(), 'taxora-akarnet-'));
  const file = path.join(dir, 'binding.json');
  try {
    await writeFile(file, '{}');
    await assert.rejects(matchOrCreateBinding(file, 'taxi@example.se'),
      /Ogiltig lokal kontobindning/);
    assert.equal(await readFile(file, 'utf8'), '{}');
  } finally {
    await rm(dir, { recursive: true, force: true });
  }
});
