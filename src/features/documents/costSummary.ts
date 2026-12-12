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
// Rendering adapters only. Missing or stale assessments never fall back to
// raw document facts or local accounting rules.
export type ExpenseCandidate = {
  revision?:string;
  costAssessment?:DocumentCostAssessment|null;
};
const serverCost = (doc:ExpenseCandidate) =>
  doc.costAssessment && doc.revision && doc.costAssessment.revision === doc.revision ? doc.costAssessment : null;

export const confirmedAllocation = (doc:ExpenseCandidate) => serverCost(doc)?.allocation ?? null;
export const isFinancingDocument = (doc:ExpenseCandidate) => serverCost(doc)?.isFinancing === true;
export const confirmedFinancingCost = (doc:ExpenseCandidate) => serverCost(doc)?.financingCost ?? null;
export const isLeaseDocument = (doc:ExpenseCandidate) => serverCost(doc)?.isLease === true;
export const confirmedLeaseCost = (doc:ExpenseCandidate) => serverCost(doc)?.leaseCost ?? null;
export const isPrivateDocument = (doc:ExpenseCandidate) => serverCost(doc)?.isPrivate === true;
export const isCostDocument = (doc:ExpenseCandidate) => serverCost(doc)?.isCost === true;

export function formatDocumentAmount(value: number, currency?: string | null) {
  return value.toLocaleString('sv-SE', {minimumFractionDigits:2, maximumFractionDigits:2}) + (currency === 'SEK' ? ' kr' : currency ? ' ' + currency : '');
}
export function formatDocumentDate(value?: string | null) {
  if (!value || !/^\d{4}-\d{2}-\d{2}$/.test(value)) return '';
  const date = new Date(value + 'T00:00:00Z');
  return Number.isNaN(date.getTime()) ? '' : new Intl.DateTimeFormat('sv-SE',{day:'numeric',month:'long',timeZone:'UTC'}).format(date);
}
