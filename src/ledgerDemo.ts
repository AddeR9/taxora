// Synthetic examples only. Integer öre avoids floating point totals in the demo.
export type DemoLine = { account: string; debit: number; credit: number };
export type DemoVoucher = { number: number; date: string; title: string; lines: DemoLine[] };
export const demoAccounts = [
  { code: '1930', name: 'Företagskonto' }, { code: '2641', name: 'Ingående moms' },
  { code: '2631', name: 'Utgående moms 6 %' }, { code: '3003', name: 'Taxiförsäljning' },
  { code: '5611', name: 'Drivmedel' }, { code: '5613', name: 'Reparation och underhåll' },
];
export const initialVouchers: DemoVoucher[] = [
  { number: 1, date: '2027-01-08', title: 'Taxiförsäljning – exempel', lines: [
    { account: '1930', debit: 5300000, credit: 0 }, { account: '3003', debit: 0, credit: 5000000 },
    { account: '2631', debit: 0, credit: 300000 }] },
  { number: 2, date: '2027-01-10', title: 'Verkstadsbesök – exempel', lines: [
    { account: '5613', debit: 120000, credit: 0 }, { account: '2641', debit: 30000, credit: 0 },
    { account: '1930', debit: 0, credit: 150000 }] },
  { number: 3, date: '2027-02-05', title: 'Taxiförsäljning – exempel', lines: [
    { account: '1930', debit: 4240000, credit: 0 }, { account: '3003', debit: 0, credit: 4000000 },
    { account: '2631', debit: 0, credit: 240000 }] },
];
export const sampleReceipt: DemoVoucher = {
  number: 4, date: '2027-02-09', title: 'Tankkvitto – exempel', lines: [
    { account: '5611', debit: 40000, credit: 0 }, { account: '2641', debit: 10000, credit: 0 },
    { account: '1930', debit: 0, credit: 50000 }],
};
export function demoSummary(vouchers: DemoVoucher[]) {
  const net = (code: string) => vouchers.flatMap(v => v.lines).filter(l => l.account === code)
    .reduce((sum, l) => sum + l.debit - l.credit, 0);
  const income = -net('3003');
  const expenses = net('5611') + net('5613');
  return { income, expenses, result: income - expenses, vat: -net('2631') - net('2641') };
}
