import type { BankRow } from './bankApi';

export type CostGroup = { key: string; rows: BankRow[] };

// Classification is a view, not a financial decision. Keep every original row
// accessible, including credits and unknown debits; never mark it private here.
export function bankCostView(rows: readonly BankRow[]) {
  const groups = new Map<string, BankRow[]>();
  const filtered: BankRow[] = [], other: BankRow[] = [], credits: BankRow[] = [], reviewed: BankRow[] = [];
  for (const row of rows) {
    if (row.review.decision !== 'unreviewed') { reviewed.push(row); continue; }
    if (row.amount >= 0) { credits.push(row); continue; }
    if (row.suggestion.queue === 'likely_private') { filtered.push(row); continue; }
    if (row.suggestion.queue !== 'likely_business' || !row.suggestion.category) { other.push(row); continue; }
    const key = row.suggestion.category;
    const group = groups.get(key);
    if (group) group.push(row); else groups.set(key, [row]);
  }
  return { groups: Array.from(groups, ([key, rows]) => ({key,rows})).sort((a,b)=>a.key.localeCompare(b.key)),
    filtered, other, credits, reviewed };
}

export function outgoingTotal(rows: readonly BankRow[]) {
  return rows.reduce((cents,row)=>cents+(row.amount<0?Math.round(-row.amount*100):0),0)/100;
}

export function searchBankRows(rows: readonly BankRow[], query: string) {
  const term=query.trim().toLocaleLowerCase('sv-SE');
  return term ? rows.filter(row=>row.description.toLocaleLowerCase('sv-SE').includes(term)||row.bookingDate.includes(term)) : rows;
}
