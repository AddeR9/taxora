import type { DocumentKind, DraftDocument } from '@/features/documents/AccountingDocuments';
import type { PlacementView } from '@/features/documents/documents-core';
import type { DocumentCostAssessment, MonthlyCostSnapshot } from '@/features/documents/costSummary';
import type { PortalDocumentAssessment } from '@/features/documents/documentAssessmentView';

type StoredDocument = { booking?: import('./PaymentConfirmationCard').BookingView | null; id: string; fileName: string; period: string | null; kind: DocumentKind; analysisState: string; status: string; adminReviewPending?:boolean; placement?: PlacementView | null; supplier?: string; documentDate?: string; grossAmount?: number; vatAmount?: number; currency?: string; incomeStatementJson?: string | null; expenseValidation?: ExpenseValidation | null; expenseAccountHint?: string | null; expenseGuidance?: ExpenseGuidance | null; revision?: string; costAssessment?: DocumentCostAssessment | null; portalAssessment?: PortalDocumentAssessment | null; hasPosting?: boolean; invoiceAllocation?: InvoiceAllocationView | null; financing?: FinancingView | null; lease?: LeaseView | null };
const base = '/api/accounting-documents';
export class DocumentRequestError extends Error {
  readonly code?: string;
  constructor(message: string, code?: string) { super(message); this.code = code; }
}
async function checked(response: Response) {
  if (response.ok) return response;
  let message = 'Det gick inte att hantera underlaget. Försök igen.';
  let code: string | undefined;
  try { const body = await response.json(); if (typeof body.message === 'string') message = body.message; if (typeof body.code === 'string') code = body.code; } catch { /* non-JSON */ }
  throw new DocumentRequestError(message, code);
}
async function csrf() {
  const response = await checked(await fetch('/api/auth/csrf', { credentials: 'include', cache: 'no-store' }));
  return (await response.json() as { token: string }).token;
}
const convert = (d: StoredDocument): DraftDocument => ({ ...d, month: d.period?.slice(0,7) ?? '' });
export async function listMonthlyCostSummaries(year:number): Promise<MonthlyCostSnapshot[]> {
  const response = await checked(await fetch(base + '/cost-months?year=' + encodeURIComponent(String(year)),
    { credentials:'include', cache:'no-store' }));
  return await response.json() as MonthlyCostSnapshot[];
}
export type DocumentPaymentDetails = {revision:string;kind:'none'|'suggested'|'recorded';paymentDate?:string|null;amount?:number|null;canRegister?:boolean;editableAllocationId?:string|null;grossAmount?:number|null;earliestPaymentDate?:string|null;latestPaymentDate?:string|null;expectedBankLinkId?:string|null;remainingAmount?:number|null;payments?:{allocationId:string;paymentDate:string;amount:number;correctableEventId?:string|null;correctableProposalId?:string|null;requiresLockedPeriodCorrection?:boolean;lockedEventId?:string|null;correctionRequested?:boolean;pendingCorrection?:{requestId:string;requestedAt:string;replacementPaymentDate?:string|null;replacementAmount?:number|null}|null;canEdit:boolean}[]|null};
export async function getDocumentPaymentDetails(id:string,revision:string,signal?:AbortSignal):Promise<DocumentPaymentDetails> {
  const response=await checked(await fetch(base+'/'+encodeURIComponent(id)+'/payment-details?revision='+encodeURIComponent(revision),
    {credentials:'include',cache:'no-store',signal}));
  return await response.json() as DocumentPaymentDetails;
}
export async function saveDocumentPayment(id:string,input:{revision:string;paymentDate:string;amount:number;replaceAllocationId?:string|null;expectedBankLinkId?:string|null;expectedActiveAllocationIds?:string[];expectedEventId?:string|null;expectedProposalId?:string|null}):Promise<void> {
  await checked(await fetch(base+'/'+encodeURIComponent(id)+'/payment-details',{
    method:'POST',credentials:'include',headers:{'X-Taxora-CSRF':await csrf(),'Content-Type':'application/json'},
    body:JSON.stringify({...input,confirmed:true})
  }));
}
export async function undoDocumentPayment(id:string,revision:string,allocationId:string,expectedEventId?:string|null,expectedProposalId?:string|null):Promise<void> {
  await checked(await fetch(base+'/'+encodeURIComponent(id)+'/payment-details/undo',{
    method:'POST',credentials:'include',headers:{'X-Taxora-CSRF':await csrf(),'Content-Type':'application/json'},
    body:JSON.stringify({revision,allocationId,confirmed:true,expectedEventId,expectedProposalId})
  }));
}
export async function requestLockedPaymentCorrection(id:string,input:{revision:string;allocationId:string;eventId:string;replacementPaymentDate?:string;replacementAmount?:number}):Promise<void> {
  await checked(await fetch(base+'/'+encodeURIComponent(id)+'/payment-details/locked-correction',{
    method:'POST',credentials:'include',headers:{'X-Taxora-CSRF':await csrf(),'Content-Type':'application/json'},
    body:JSON.stringify({...input,confirmed:true})
  }));
}
export async function withdrawLockedPaymentCorrection(id:string,input:{revision:string;eventId:string;requestId:string}):Promise<void> {
  await checked(await fetch(base+'/'+encodeURIComponent(id)+'/payment-details/locked-correction/withdraw',{
    method:'POST',credentials:'include',headers:{'X-Taxora-CSRF':await csrf(),'Content-Type':'application/json'},
    body:JSON.stringify({...input,confirmed:true})
  }));
}
export type MonthlyPaymentProposal = {documentId:string;revision:string;name:string;paymentDate:string;amount:number};
export async function getMonthlyPaymentProposals(month:string,signal?:AbortSignal):Promise<{available:boolean;items:MonthlyPaymentProposal[]}> {
  const response=await checked(await fetch(base+'/payment-proposals?month='+encodeURIComponent(month+'-01'),
    {credentials:'include',cache:'no-store',signal}));
  return await response.json();
}
export async function confirmMonthlyPaymentProposals(month:string,items:MonthlyPaymentProposal[]):Promise<{count:number}> {
  const response=await checked(await fetch(base+'/payment-proposals/confirm',{
    method:'POST',credentials:'include',headers:{'X-Taxora-CSRF':await csrf(),'Content-Type':'application/json'},
    body:JSON.stringify({month:month+'-01',items:items.map(({documentId,revision,paymentDate,amount})=>({documentId,revision,paymentDate,amount})),confirmed:true})
  }));
  return await response.json();
}
export async function repairVehicleTaxNotice(id:string,revision:string):Promise<DraftDocument> {
  const response=await checked(await fetch(base+'/'+encodeURIComponent(id)+'/repair-vehicle-tax',{
    method:'POST',credentials:'include',headers:{'X-Taxora-CSRF':await csrf(),'Content-Type':'application/json'},
    body:JSON.stringify({revision})
  }));
  return convert(await response.json() as StoredDocument);
}
export async function listDocuments(signal?: AbortSignal): Promise<DraftDocument[]> {
  const result: DraftDocument[] = [];
  for (let page = 0; page <= 10000; page++) {
    const response = await checked(await fetch(base + '?page=' + page, { credentials: 'include', cache: 'no-store', signal }));
    const rows = await response.json() as StoredDocument[];
    result.push(...rows.map(convert));
    if (rows.length < 200) return result;
  }
  throw new Error('För många underlag för att visa hela listan.');
}
export type UploadResult = { reportImported: true; alreadyPresent: boolean; reportId: string; period: string; periods?: string[]; importedCount?: number } | { reportImported: false; document: DraftDocument };
export async function uploadDocument(file: File): Promise<UploadResult> {
  const form = new FormData(); form.append('file', file);
  const response = await checked(await fetch(base, { method: 'POST', credentials: 'include', headers: { 'X-Taxora-CSRF': await csrf() }, body: form }));
  const body = await response.json();
  return body.reportImported === true ? body as Extract<UploadResult, {reportImported:true}> : {reportImported:false, document:convert(body as StoredDocument)};
}
export async function correctDocumentCategory(id:string,revision:string,category:string|{localName:string|null}):Promise<DraftDocument> {
  const response=await checked(await fetch(base+'/'+encodeURIComponent(id)+'/category',{
    method:'PUT',credentials:'include',headers:{'X-Taxora-CSRF':await csrf(),'Content-Type':'application/json'},
    body:JSON.stringify(typeof category!=='string'
      ? {revision,localOnly:true,localName:category.localName} : {revision,category})
  }));
  return convert(await response.json() as StoredDocument);
}
export async function saveDocument(doc: DraftDocument) {
  await checked(await fetch(base + '/' + encodeURIComponent(doc.id), { method: 'PUT', credentials: 'include', headers: { 'X-Taxora-CSRF': await csrf(), 'Content-Type': 'application/json' }, body: JSON.stringify({ month: doc.month || null, kind: doc.kind }) }));
}
export async function excludeDocument(id: string): Promise<string | null> {
  const response = await checked(await fetch(base + '/' + encodeURIComponent(id), { method: 'DELETE', credentials: 'include', headers: { 'X-Taxora-CSRF': await csrf() } }));
  return response.headers.get('X-Taxora-Excluded-Revision');
}

export async function restoreDocument(id: string, revision: string): Promise<void> {
  await checked(await fetch(base + '/' + encodeURIComponent(id) + '/restore', {
    method: 'POST', credentials: 'include',
    headers: { 'X-Taxora-CSRF': await csrf(), 'Content-Type': 'application/json' },
    body: JSON.stringify({ revision })
  }));
}

export async function retryIncomeDocument(id: string): Promise<DraftDocument> {
  const response = await checked(await fetch(base + '/' + encodeURIComponent(id) + '/retry-income', {method:'POST', credentials:'include', headers:{'X-Taxora-CSRF':await csrf()}}));
  return convert(await response.json() as StoredDocument);
}

export type ExpenseValidation = { isStructurallyValid: boolean; netAmount: number | null; issues: string[] };
export type ExpensePreview = { revision: string; ruleVersion: string; preview: { hasBalancedPreview: boolean; lines: {account:string; debit:number; credit:number}[]; issues:string[] } };
export async function previewExpense(id: string, input: {expenseAccount:string; paymentAccount:string; deductibleVat:number; paymentConfirmed:boolean; vatConfirmed:boolean}): Promise<ExpensePreview> {
  const response = await checked(await fetch(base + '/' + encodeURIComponent(id) + '/expense-preview', {
    method:'POST', credentials:'include', cache:'no-store',
    headers:{'X-Taxora-CSRF':await csrf(),'Content-Type':'application/json'}, body:JSON.stringify(input)
  }));
  return await response.json() as ExpensePreview;
}

export type ExpenseGuidance = { state: 'special_review' | 'needs_information'; suggestedAccount: string | null; suggestedDeductibleVat: number | null; questions: string[] };

export type LineAllocation = {index:number; businessPercent:number};
export type SavedAllocation = {choices:LineAllocation[]; businessAmount:number; privateAmount:number};
export type InvoiceAllocationView = {lines:{description:string|null;amount:number|null;nature:string;subscription_suffix?:string|null}[];allocation:SavedAllocation|null};
export async function saveInvoiceAllocation(id:string, revision:string, choices:LineAllocation[]):Promise<{revision:string;allocation:SavedAllocation;costAssessment?:DocumentCostAssessment|null;portalAssessment?:PortalDocumentAssessment|null}> {
  const response = await checked(await fetch(base+'/'+encodeURIComponent(id)+'/invoice-allocation',{
    method:'PUT',credentials:'include',cache:'no-store',headers:{'X-Taxora-CSRF':await csrf(),'Content-Type':'application/json'},
    body:JSON.stringify({revision,choices})
  }));
  return await response.json();
}

export async function allocationSuggestions(id:string):Promise<{revision:string;choices:LineAllocation[];priceChangedIndices?:number[]}> {
  const response = await checked(await fetch(base+'/'+encodeURIComponent(id)+'/allocation-suggestions',{credentials:'include',cache:'no-store'}));
  return await response.json();
}

export type LoanRegistrationProposal={label:string;lender:string;referenceSuffix:string;vehicleModel:string|null;vehicleRegistration:string|null;reportedBalance:number|null;balanceBasis:string|null};
export type FinancingView={breakdown:{principal:number;interest:number;fees:number;rounding:number;total:number;costAmount:number};confirmed:boolean;loanId?:string|null;proposal?:LoanRegistrationProposal|null};
export type LoanMatchCandidate={id:string;revision:string;label:string;lender:string;referenceSuffix:string|null;vehicleRegistration:string|null;vehicleModel:string|null};
export type LoanMatch={state:'new'|'match'|'review'|'unavailable'|'linked';candidate?:LoanMatchCandidate|null};
export async function getLoanMatch(id:string):Promise<{revision:string;match:LoanMatch}>{
  const response=await checked(await fetch(base+'/'+encodeURIComponent(id)+'/loan-match',{credentials:'include',cache:'no-store'}));
  return response.json();
}
export async function confirmLoan(id:string,revision:string,registerLoan=false,registerVehicle=false,existingLoanId?:string,existingLoanRevision?:string):Promise<{revision:string;financing:FinancingView;costAssessment?:DocumentCostAssessment|null;portalAssessment?:PortalDocumentAssessment|null}>{
  const response=await checked(await fetch(base+'/'+encodeURIComponent(id)+'/loan-confirmation',{
    method:'PUT',credentials:'include',cache:'no-store',headers:{'X-Taxora-CSRF':await csrf(),'Content-Type':'application/json'},
    body:JSON.stringify({revision,confirmed:true,registerLoan,registerVehicle,existingLoanId,existingLoanRevision})
  }));
  return await response.json();
}

export type LeaseView={state:'periodic'|'special_review';breakdown:{periodicAmount:number;fees:number;rounding:number;total:number}|null;confirmed:boolean;lines?:{description:string|null;amount:number|null;nature:string}[]|null};
export async function confirmLease(id:string,revision:string):Promise<{revision:string;lease:LeaseView;costAssessment?:DocumentCostAssessment|null;portalAssessment?:PortalDocumentAssessment|null}>{
  const response=await checked(await fetch(base+'/'+encodeURIComponent(id)+'/lease-confirmation',{
    method:'PUT',credentials:'include',cache:'no-store',headers:{'X-Taxora-CSRF':await csrf(),'Content-Type':'application/json'},
    body:JSON.stringify({revision,confirmed:true})
  }));
  return response.json();
}

export type PlacementPayment = 'business' | 'private';
async function placementDecision(id:string,action:'accept'|'reject',proposalId:string,revision:string,payment?:PlacementPayment):Promise<string>{
  const response=await checked(await fetch(base+'/'+encodeURIComponent(id)+'/placement/'+action,{
    method:'POST',credentials:'include',cache:'no-store',headers:{'X-Taxora-CSRF':await csrf(),'Content-Type':'application/json'},
    body:JSON.stringify({proposalId,revision,payment:payment??null,confirmed:true})
  }));
  return (await response.json() as {message:string}).message;
}
export const acceptPlacement=(id:string,proposalId:string,revision:string,payment?:PlacementPayment)=>placementDecision(id,'accept',proposalId,revision,payment);
export const rejectPlacement=(id:string,proposalId:string,revision:string)=>placementDecision(id,'reject',proposalId,revision);
export async function acceptAllPlacements():Promise<string>{
  const response=await checked(await fetch(base+'/placements/accept-all',{
    method:'POST',credentials:'include',cache:'no-store',headers:{'X-Taxora-CSRF':await csrf(),'Content-Type':'application/json'},
    body:JSON.stringify({confirmed:true})
  }));
  return (await response.json() as {message:string}).message;
}