export type DocumentCostAssessment = {
  revision:string; isCost:boolean; isPrivate:boolean; isFinancing:boolean; isLease:boolean;
  allocation:{businessAmount:number;privateAmount:number}|null;
  financingCost:number|null; leaseCost:number|null; amount:number|null;
};
export type MonthlyCostSummary = {total:number|null; included:number; omitted:number; unclassified:number; incomplete:boolean};
export type MonthlyCostSnapshot = {
  month:string; summary:MonthlyCostSummary;
  documents:{id:string;revision:string;analysisState:string;status:string}[];
};
// No economic decisions in this adapter: only validate that both views describe
// the same set of documents and revisions. Never display a stale server total.
export function currentMonthlyCost(snapshot:MonthlyCostSnapshot|undefined,
    documents:{id:string;revision?:string;analysisState:string;status:string}[]):MonthlyCostSummary|null {
  if(!snapshot || snapshot.documents.length!==documents.length) return null;
  const stamps=new Map(snapshot.documents.map(d=>[d.id,d]));
  const ids=new Set(documents.map(d=>d.id));
  if(stamps.size!==snapshot.documents.length||ids.size!==documents.length) return null;
  return documents.every(d=>{
    const stamp=stamps.get(d.id);
    return stamp && d.revision && stamp.revision===d.revision &&
      stamp.analysisState===d.analysisState && stamp.status===d.status;
  }) ? snapshot.summary : null;
}
export type ExpenseCandidate = {
  id: string; kind: string; analysisState: string; status: string;
  revision?:string; costAssessment?:DocumentCostAssessment|null;
  isExpenseCandidate?: boolean; supplier?: string | null; documentDate?: string | null;
  grossAmount?: number | null; currency?: string | null; incomeStatementJson?: string | null;
  lease?: {state:string;breakdown:{periodicAmount:number;fees:number;rounding:number;total:number}|null;confirmed:boolean}|null;
  financing?: {breakdown:{principal:number;interest:number;fees:number;rounding:number;total:number;costAmount:number};confirmed:boolean} | null;
  invoiceAllocation?: { allocation: { businessAmount: number; privateAmount: number } | null } | null;
};
// A present assessment is authoritative for its revision. Null or a mismatched
// revision means the current assessment is unavailable, never a local approval.
// Undefined is retained only for old API responses and existing fixtures during migration.
const serverCost = (doc:ExpenseCandidate) =>
  doc.costAssessment && doc.revision && doc.costAssessment.revision === doc.revision ? doc.costAssessment : null;
function eligible(doc: ExpenseCandidate): boolean {
  return (doc.kind === 'receipt' || doc.kind === 'invoice') &&
    !doc.incomeStatementJson && !['queued','processing','failed','manual_akarnet','income_review'].includes(doc.analysisState) &&
    doc.status !== 'excluded';
}
const asCents = (amount: number | null | undefined) =>
  typeof amount === 'number' && Number.isFinite(amount) ? Math.round(amount * 100) : NaN;

// The server-confirmed allocation is an allocation of gross outlay, not a journal entry.
export function confirmedAllocation(doc: ExpenseCandidate) {
  if(doc.costAssessment !== undefined) return serverCost(doc)?.allocation ?? null;
  const allocation = doc.invoiceAllocation?.allocation;
  if (!eligible(doc) || doc.analysisState !== 'sorted' || doc.currency !== 'SEK' || !allocation) return null;
  const gross = asCents(doc.grossAmount), business = asCents(allocation.businessAmount), privatePart = asCents(allocation.privateAmount);
  if (![gross,business,privatePart,business+privatePart].every(Number.isSafeInteger) ||
      gross <= 0 || business < 0 || privatePart < 0 || business + privatePart !== gross) return null;
  return { businessAmount: business / 100, privateAmount: privatePart / 100 };
}
export function isFinancingDocument(doc:ExpenseCandidate):boolean {
  if(doc.costAssessment !== undefined) return serverCost(doc)?.isFinancing === true;
  return eligible(doc)&&doc.analysisState==='sorted'&&doc.kind==='invoice'&&doc.currency==='SEK'&&!!doc.financing;
}
export function confirmedFinancingCost(doc:ExpenseCandidate):number|null{
  if(doc.costAssessment !== undefined) return serverCost(doc)?.financingCost ?? null;
  if(!isFinancingDocument(doc)||!doc.financing?.confirmed)return null;
  const b=doc.financing.breakdown;
  const [principal,interest,fees,rounding,total,cost,gross]=[b.principal,b.interest,b.fees,b.rounding,b.total,b.costAmount,doc.grossAmount].map(asCents);
  if(![principal,interest,fees,rounding,total,cost,gross,principal+cost,interest+fees+rounding].every(Number.isSafeInteger)||
    principal<=0||interest<0||fees<0||Math.abs(rounding)>100*200||cost<0||principal+cost!==total||interest+fees+rounding!==cost||total!==gross)return null;
  return cost/100;
}
export function isLeaseDocument(doc:ExpenseCandidate):boolean{
  if(doc.costAssessment !== undefined) return serverCost(doc)?.isLease === true;
  return eligible(doc)&&!!doc.lease;
}
export function confirmedLeaseCost(doc:ExpenseCandidate):number|null{
  if(doc.costAssessment !== undefined) return serverCost(doc)?.leaseCost ?? null;
  const b=doc.lease?.breakdown;
  if(!isLeaseDocument(doc)||doc.kind!=='invoice'||doc.analysisState!=='sorted'||doc.currency!=='SEK'||doc.lease?.state!=='periodic'||!doc.lease.confirmed||!b)return null;
  const [periodic,fees,rounding,total,gross]=[b.periodicAmount,b.fees,b.rounding,b.total,doc.grossAmount].map(asCents);
  if(![periodic,fees,rounding,total,gross,periodic+fees+rounding].every(Number.isSafeInteger)||periodic<=0||fees<0||total<=0||periodic+fees+rounding!==total||total!==gross)return null;
  return total/100;
}
export function isPrivateDocument(doc: ExpenseCandidate): boolean {
  if(doc.costAssessment !== undefined) return serverCost(doc)?.isPrivate === true;
  return !doc.lease && !doc.financing && confirmedAllocation(doc)?.businessAmount === 0;
}
export function isCostDocument(doc: ExpenseCandidate): boolean {
  if(doc.costAssessment !== undefined) return serverCost(doc)?.isCost === true;
  if (!eligible(doc)) return false;
  if(doc.lease)return confirmedLeaseCost(doc)!==null;
  if(doc.financing)return confirmedFinancingCost(doc)!==null;
  // A required but unconfirmed allocation must never fall back to the full invoice.
  if (doc.invoiceAllocation) return (confirmedAllocation(doc)?.businessAmount ?? 0) > 0;
  return doc.isExpenseCandidate === true;
}
export function costSummary(documents: ExpenseCandidate[]) {
  const unique = [...new Map(documents.map(doc => [doc.id, doc])).values()];
  const costs = unique.filter(isCostDocument);
  const privateDocs = unique.filter(isPrivateDocument);
  let cents = 0, included = 0, omitted = 0;
  const keys = new Map<string, number>();
  const fingerprint = (d: ExpenseCandidate) => d.supplier?.trim() && d.documentDate && d.grossAmount != null && d.currency
    ? JSON.stringify([d.supplier.trim().toLowerCase(), d.documentDate, d.grossAmount, d.currency]) : null;
  for (const d of [...costs,...privateDocs]) {
    const key = fingerprint(d);
    if (key) keys.set(key, (keys.get(key) ?? 0) + 1);
  }
  for (const d of costs) {
    const value = asCents(d.costAssessment !== undefined ? serverCost(d)?.amount :
      confirmedLeaseCost(d) ?? confirmedFinancingCost(d) ?? confirmedAllocation(d)?.businessAmount ?? d.grossAmount);
    const key = fingerprint(d);
    // Compare the original invoice, not the allocated share, for possible duplicates.
    if (d.currency !== 'SEK' || !Number.isSafeInteger(value) || !Number.isSafeInteger(cents + value) || (key && (keys.get(key) ?? 0) > 1)) {
      omitted++; continue;
    }
    cents += value; included++;
  }
  const unclassified = unique.filter(d => !isCostDocument(d) && !isPrivateDocument(d) && !d.incomeStatementJson &&
    !['manual_akarnet','income_review'].includes(d.analysisState) && d.status !== 'excluded').length;
  const incomplete = omitted > 0 || unclassified > 0;
  return { total: included > 0 ? cents / 100 : privateDocs.length > 0 && !incomplete ? 0 : null, included, omitted, unclassified, incomplete };
}
export function formatDocumentAmount(value: number, currency?: string | null) {
  return value.toLocaleString('sv-SE', {minimumFractionDigits:2, maximumFractionDigits:2}) + (currency === 'SEK' ? ' kr' : currency ? ' ' + currency : '');
}
export function formatDocumentDate(value?: string | null) {
  if (!value || !/^\d{4}-\d{2}-\d{2}$/.test(value)) return '';
  const date = new Date(value + 'T00:00:00Z');
  return Number.isNaN(date.getTime()) ? '' : new Intl.DateTimeFormat('sv-SE',{day:'numeric',month:'long',timeZone:'UTC'}).format(date);
}
