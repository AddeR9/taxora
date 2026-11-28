export type ExpenseCandidate = {
  id: string; kind: string; analysisState: string; status: string;
  isExpenseCandidate?: boolean; supplier?: string | null; documentDate?: string | null;
  grossAmount?: number | null; currency?: string | null; incomeStatementJson?: string | null;
};
export function isCostDocument(doc: ExpenseCandidate): boolean {
  return doc.isExpenseCandidate === true && (doc.kind === 'receipt' || doc.kind === 'invoice') &&
    !doc.incomeStatementJson && !['queued','processing','failed','manual_akarnet','income_review'].includes(doc.analysisState) &&
    doc.status !== 'excluded';
}
export function costSummary(documents: ExpenseCandidate[]) {
  const unique = [...new Map(documents.map(doc => [doc.id, doc])).values()];
  const costs = unique.filter(isCostDocument);
  let cents = 0, included = 0, omitted = 0;
  const keys = new Map<string, number>();
  const fingerprint = (d: ExpenseCandidate) => d.supplier?.trim() && d.documentDate && d.grossAmount != null && d.currency
    ? JSON.stringify([d.supplier.trim().toLowerCase(), d.documentDate, d.grossAmount, d.currency]) : null;
  for (const d of costs) {
    const key = fingerprint(d);
    if (key) keys.set(key, (keys.get(key) ?? 0) + 1);
  }
  for (const d of costs) {
    const amount = d.grossAmount;
    const value = typeof amount === 'number' ? Math.round(amount * 100) : NaN;
    const key = fingerprint(d);
    // Same supplier/date/amount can be legitimate; do not silently count or discard
    // either document as a duplicate. Omit the group from the provisional total.
    if (d.currency !== 'SEK' || !Number.isSafeInteger(value) || !Number.isSafeInteger(cents + value) || (key && (keys.get(key) ?? 0) > 1)) {
      omitted++; continue;
    }
    cents += value; included++;
  }
  const unclassified = unique.filter(d => !isCostDocument(d) && !d.incomeStatementJson &&
    !['manual_akarnet','income_review'].includes(d.analysisState) && d.status !== 'excluded').length;
  return { total: included > 0 ? cents / 100 : null, included, omitted, unclassified, incomplete: omitted > 0 || unclassified > 0 };
}
export function formatDocumentAmount(value: number, currency?: string | null) {
  return value.toLocaleString('sv-SE', {minimumFractionDigits:2, maximumFractionDigits:2}) + (currency === 'SEK' ? ' kr' : currency ? ' ' + currency : '');
}
export function formatDocumentDate(value?: string | null) {
  if (!value || !/^\d{4}-\d{2}-\d{2}$/.test(value)) return '';
  const date = new Date(value + 'T00:00:00Z');
  return Number.isNaN(date.getTime()) ? '' : new Intl.DateTimeFormat('sv-SE',{day:'numeric',month:'long',timeZone:'UTC'}).format(date);
}
