export const categories = ['Drivmedel', 'Biltvätt', 'Reparation', 'Försäkring', 'Övrigt'] as const;
export type Fields = { date: string; total: string; vat: string; category: string };
export type DemoCase = { id: string; company: string; title: string; issue: string; type: 'analysis' | 'posting'; original: Fields; interpreted: Fields };
export const samples: DemoCase[] = [
  { id: 'DEMO-001', company: 'Exempel Taxi 1', title: 'Tankkvitto', issue: 'Moms saknas', type: 'analysis', original: { date: '2027-02-09', total: '500', vat: '100', category: 'Drivmedel' }, interpreted: { date: '2027-02-09', total: '500', vat: '', category: 'Drivmedel' } },
  { id: 'DEMO-002', company: 'Exempel Taxi 2', title: 'Verkstadsfaktura', issue: 'Okänd kostnadstyp', type: 'posting', original: { date: '2027-02-11', total: '1500', vat: '300', category: 'Reparation' }, interpreted: { date: '2027-02-11', total: '1500', vat: '300', category: '' } },
  { id: 'DEMO-003', company: 'Exempel Taxi 3', title: 'Biltvätt', issue: 'Datum saknas', type: 'analysis', original: { date: '2027-02-14', total: '250', vat: '50', category: 'Biltvätt' }, interpreted: { date: '', total: '250', vat: '50', category: 'Biltvätt' } },
];
export const labels: Record<keyof Fields, string> = { date: 'Datum', total: 'Belopp', vat: 'Moms', category: 'Kostnadstyp' };
export function cents(value: string): number | null {
  const clean = value.trim().replace(',', '.');
  if (!/^\d{1,10}(\.\d{1,2})?$/.test(clean)) return null;
  const [whole, fraction = ''] = clean.split('.');
  return Number(whole) * 100 + Number(fraction.padEnd(2, '0'));
}
export function normalize(fields: Fields): Fields | null {
  const total = cents(fields.total), vat = cents(fields.vat);
  const date = new Date(fields.date + 'T00:00:00Z');
  if (!/^\d{4}-\d{2}-\d{2}$/.test(fields.date) || !Number.isFinite(date.getTime()) || date.toISOString().slice(0, 10) !== fields.date ||
    total === null || total <= 0 || vat === null || vat > total || !categories.some(c => c === fields.category)) return null;
  return { ...fields, total: (total / 100).toFixed(2), vat: (vat / 100).toFixed(2) };
}
export type Audit = { id: string; action: 'Godkänt' | 'Behöver kompletteras'; timestamp: string; actor: 'Support (demo)'; before: Fields; after: Fields | null };
export function nextPending(cases: DemoCase[], currentId: string, actions: Audit[]): DemoCase | undefined {
  const index = cases.findIndex(c => c.id === currentId);
  return [...cases.slice(index + 1), ...cases.slice(0, index + 1)].find(c => !actions.some(a => a.id === c.id));
}
