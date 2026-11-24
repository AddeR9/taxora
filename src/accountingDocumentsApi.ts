import type { DocumentKind, DraftDocument } from './AccountingDocuments';

type StoredDocument = { id: string; fileName: string; period: string | null; kind: DocumentKind; analysisState: string; status: string; supplier?: string; documentDate?: string; grossAmount?: number; vatAmount?: number; currency?: string };
const base = '/api/accounting-documents';
async function checked(response: Response) {
  if (response.ok) return response;
  let message = 'Dokumentåtgärden misslyckades (' + response.status + ').';
  try { const body = await response.json(); message = body.message || body.detail || message; } catch { /* non-JSON */ }
  throw new Error(message);
}
async function csrf() {
  const response = await checked(await fetch('/api/auth/csrf', { credentials: 'include', cache: 'no-store' }));
  return (await response.json() as { token: string }).token;
}
const convert = (d: StoredDocument): DraftDocument => ({ ...d, month: d.period?.slice(0,7) ?? '' });
export async function listDocuments(): Promise<DraftDocument[]> {
  const result: DraftDocument[] = [];
  for (let page = 0; page <= 10000; page++) {
    const response = await checked(await fetch(base + '?page=' + page, { credentials: 'include', cache: 'no-store' }));
    const rows = await response.json() as StoredDocument[];
    result.push(...rows.map(convert));
    if (rows.length < 200) return result;
  }
  throw new Error('För många underlag för att visa hela listan.');
}
export async function uploadDocument(file: File): Promise<DraftDocument> {
  const form = new FormData(); form.append('file', file);
  const response = await checked(await fetch(base, { method: 'POST', credentials: 'include', headers: { 'X-Taxora-CSRF': await csrf() }, body: form }));
  return convert(await response.json() as StoredDocument);
}
export async function saveDocument(doc: DraftDocument) {
  await checked(await fetch(base + '/' + encodeURIComponent(doc.id), { method: 'PUT', credentials: 'include', headers: { 'X-Taxora-CSRF': await csrf(), 'Content-Type': 'application/json' }, body: JSON.stringify({ month: doc.month || null, kind: doc.kind }) }));
}
export async function excludeDocument(id: string) {
  await checked(await fetch(base + '/' + encodeURIComponent(id), { method: 'DELETE', credentials: 'include', headers: { 'X-Taxora-CSRF': await csrf() } }));
}
