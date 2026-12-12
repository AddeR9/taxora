import type { BankRow, LinkInput } from '@/features/bank/bankApi';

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

export const suggestedCostCategory=(row:BankRow):string|null=>{
  if(row.amount>=0||row.suggestion.queue!=='likely_business'||!row.suggestion.category)return null;
  // Loan payments can include principal. Do not bulk-confirm them as costs.
  if(row.suggestion.category==='financing')return null;
  return ({fuel_or_vehicle_purchase:'fuel',service_or_parts:'service'} as Record<string,string>)[row.suggestion.category]||row.suggestion.category;
};
export const isConfirmedCost=(row:BankRow)=>row.amount<0&&(row.review.decision==='business'||row.review.decision==='mixed')&&
  typeof row.review.businessAmount==='number'&&row.review.businessAmount>0&&!!row.review.category;
export const isProposedCost=(row:BankRow)=>row.review.decision==='unreviewed'&&!!suggestedCostCategory(row);
export const reviewKey=(row:BankRow)=>row.id+':'+row.review.version;
export const displayedCost=(row:BankRow)=>isConfirmedCost(row)?row.review.businessAmount!:isProposedCost(row)?-row.amount:0;
export function visibleCostGroups(rows:readonly BankRow[],overrides:Record<string,string>={}){
  const groups=new Map<string,BankRow[]>();
  for(const row of rows){
    if(!isConfirmedCost(row)&&!isProposedCost(row))continue;
    const cat=isConfirmedCost(row)?row.review.category!:overrides[reviewKey(row)]||suggestedCostCategory(row)!;
    const group=groups.get(cat)||[];group.push(row);groups.set(cat,group);
  }
  return Array.from(groups,([key,rows])=>({key,rows,total:rows.reduce((n,r)=>n+Math.round(displayedCost(r)*100),0)/100})).sort((a,b)=>a.key.localeCompare(b.key));
}
export function proposedReviews(rows:readonly BankRow[],overrides:Record<string,string>={}){
  return rows.filter(isProposedCost).map(r=>({transactionId:r.id,version:r.review.version,decision:'business',category:overrides[reviewKey(r)]||suggestedCostCategory(r),businessAmount:-r.amount}));
}

// A match is evidence to review, never a new cost or a posting.
export function bankLinkInput(row:BankRow):LinkInput|null {
  const match=row.documentMatch;
  return isConfirmedCost(row)&&match?.state==='suggested'&&match.documentId&&match.documentRevision&&
    (!match.paymentId||(row.review.decision==='business'&&row.review.businessAmount===-row.amount))
    ?{transactionId:row.id,reviewVersion:row.review.version,documentId:match.documentId,documentRevision:match.documentRevision,...(match.paymentId?{paymentId:match.paymentId,confirmedPaymentDate:match.confirmedPaymentDate}:{})}:null;
}
export function bankMatchQueue(rows:readonly BankRow[]){
  const ready:BankRow[]=[], pending:BankRow[]=[];
  for(const row of rows){
    if(bankLinkInput(row))ready.push(row);
    else if(isProposedCost(row)&&row.documentMatch?.state==='suggested'&&row.documentMatch.documentId&&row.documentMatch.documentRevision)pending.push(row);
  }
  return {ready,pending,bulk:ready.filter(row=>!row.documentMatch?.matchBasis)};
}
