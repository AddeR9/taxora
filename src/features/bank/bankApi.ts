export type BankAccount={id:string;label:string;kind:string;identified?:boolean};
export type BankBatch={id:string;accountId:string;periodStart:string;periodEnd:string;rowCount:number;alreadyImported?:boolean;workbookFormat?:string|null};
export type Review={version:number;decision:string;category:string|null;businessAmount:number|null};
export type BankDocumentMatch={state:'suggested'|'ambiguous'|'none'|'unavailable'|'linked'|'stale'|'reserved';documentId?:string|null;documentRevision?:string|null;linkId?:string|null;paymentId?:string|null;confirmedPaymentDate?:string|null;matchBasis?:'due_date'|'placement_month'|'payment_date'|'manual_payment'|null};
export type BankRow={bankSource?:string|null;id:string;rowNumber:number;bookingDate:string;description:string;amount:number;suggestion:{queue:string;category:string|null};review:Review;documentMatch?:BankDocumentMatch};
export type ReviewInput=Review&{transactionId:string};
export type ManualDraft={id:string;expenseDate:string;merchant:string;amount:number;category:string;payment:string;documentId:string|null;note:string|null};
export type BankSourceSummary={bankSource:string;transactionCount:number;confirmedCount:number;confirmedAmount:number;linkedCount:number;linkedAmount:number};
export type BankCostMonth={month:string;transactionCount:number;confirmedCount:number;confirmedAmount:number;linkedCount:number;linkedAmount:number;banks?:BankSourceSummary[]|null};
export type LinkInput={transactionId:string;reviewVersion:number;documentId:string;documentRevision:string;paymentId?:string;confirmedPaymentDate?:string|null;explicitSelection?:boolean};
export type ManualBankPaymentCandidate={documentId:string;documentRevision:string;paymentId:string;supplier:string;paymentDate:string;amount:number};
export type BankInstallmentGroup={documentId:string;documentRevision:string;supplier:string;documentDate:string;latestPaymentDate:string;invoiceAmount?:number;rows:{transactionId:string;reviewVersion:number;bookingDate:string;amount:number}[]};
export type BankInspection={format:string;periodStart:string;periodEnd:string;rowCount:number;accountId:string|null;accountLabel:string|null;accountSuffix:string|null};
export const workbookFile=(file:File)=>/\.(xls|xlsx)$/i.test(file.name);
export const workbookBase64=(file:File)=>new Promise<string>((resolve,reject)=>{if(file.size>2000000){reject(new Error('Excel-filen överstiger 2 MB.'));return;}const r=new FileReader();r.onerror=()=>reject(new Error('Filen kunde inte läsas.'));r.onload=()=>resolve(String(r.result).split(',')[1]||'');r.readAsDataURL(file);});
const base='/api/bank-import';
const messages:Record<string,string>={invoice_match_individual_review:'Kontrollera och koppla fakturaförslag med osäkert betalningsdatum en i taget.',link_changed:'Underlaget eller betalningen har ändrats eller är redan kopplat. Ladda om sidan och kontrollera igen.',bank_month_limit:'Månaden innehåller fler än 5 000 betalningar. Kontakta support; inga kostnader har bekräftats.',bank_account_mismatch:'Kontoutdraget hör till ett annat konto. Inget importerades.',bank_account_required:'Bekräfta vilket konto utdraget gäller.',bank_existing_account:'Samma utdrag finns på ett tidigare konto. Välj det kontot för att undvika dubbletter.',unsupported_bank_format:'Bankformatet är ännu inte godkänt. Ingen transaktion importerades. Kontakta support för formatgranskning.',bank_balance_mismatch:'Saldot stämmer inte mellan transaktionerna. Ingen rad importerades.',invalid_bank_period:'Perioden i kontoutdraget kunde inte verifieras.',invalid_bank_row:'En transaktionsrad kunde inte verifieras. Ingen rad importerades.',invalid_bank_order:'Transaktionernas ordning stämmer inte med bankformatet.',invalid_workbook:'Excel-filen kunde inte läsas säkert.',bank_file_size:'Excel-filen är tom, för stor eller för komplex. Max 2 MB.',overlapping_period_review:'Perioden överlappar ett annat kontoutdrag. Välj en period som inte redan importerats.',unsupported_header:'Filens rubriker stöds inte. Använd date;description;amount.',account_label_exists:'Kontot finns redan. Välj det i listan.',review_changed:'Transaktionen har ändrats. Ladda om listan innan du försöker igen.',invalid_review:'Kontrollera kategori och företagsbelopp.',draft_changed:'Utkastet har redan sparats eller ändrats. Ladda om listan.'};
export class BankRequestError extends Error{constructor(message:string,readonly code:string){super(message);}}
async function request<T>(path:string,method='GET',body?:unknown):Promise<T>{
  const headers:Record<string,string>={};
  if(method!=='GET'){
    const csrf=await fetch('/api/auth/csrf',{credentials:'include',cache:'no-store'});
    if(!csrf.ok)throw new Error('Kunde inte verifiera sessionen.');
    headers['X-Taxora-CSRF']=(await csrf.json()).token;
    headers['Content-Type']='application/json';
  }
  const response=await fetch(base+path,{method,headers,credentials:'include',cache:'no-store',body:body===undefined?undefined:JSON.stringify(body)});
  if(!response.ok){let code='';try{code=(await response.json()).code||'';}catch{/* non-JSON */}throw new BankRequestError(messages[code]||'Kunde inte spara eller hämta uppgifterna. Kontrollera dina val och försök igen.',code);}
  return response.json() as Promise<T>;
}
export const bankApi={
  confirmLinks:(month:string,links:LinkInput[])=>request<{count:number}>('/costs/'+encodeURIComponent(month)+'/links','PUT',{links,confirmed:true}),
  installments:(month:string,manual=false)=>request<{available:boolean;groups:BankInstallmentGroup[]}>('/costs/'+encodeURIComponent(month)+'/installments'+(manual?'?manual=true':'')),
  confirmInstallments:(group:BankInstallmentGroup,dates:Record<string,string>,explicitSelection=false)=>request<{count:number}>('/links/confirm-installments','PUT',{documentId:group.documentId,documentRevision:group.documentRevision,items:group.rows.map(r=>({transactionId:r.transactionId,reviewVersion:r.reviewVersion,paymentDate:dates[r.transactionId]??r.bookingDate})),confirmed:true,explicitSelection}),
  manualPaymentCandidates:(row:BankRow)=>request<ManualBankPaymentCandidate[]>('/links/manual-payment-candidates/'+encodeURIComponent(row.id)+'?reviewVersion='+row.review.version),
  attachPayment:(link:LinkInput)=>request<{count:number}>('/links/attach-payment','PUT',{...link,confirmed:true}),
  releaseLink:(linkId:string)=>request<{count:number}>('/links/release','PUT',{linkId,confirmed:true}),
  analysisStatus:(month:string)=>request<{state:string}>('/analysis/'+encodeURIComponent(month)),
  costMonths:()=>request<BankCostMonth[]>('/cost-months'),
  monthCosts:(month:string)=>request<BankRow[]>('/costs/'+encodeURIComponent(month)),
  documentMatches:(month:string)=>request<{available:boolean;rows:BankRow[]}>('/costs/'+encodeURIComponent(month)+'?forDocuments=true'),
  reviewMonth:(month:string,rows:ReviewInput[])=>request<{count:number}>('/costs/'+encodeURIComponent(month)+'/reviews','PUT',{rows,confirmed:true}),
  accounts:()=>request<BankAccount[]>('/accounts'),
  createAccount:(label:string,kind:string)=>request<BankAccount>('/accounts','POST',{label,kind,confirmed:true}),
  batches:(id:string)=>request<BankBatch[]>('/accounts/'+encodeURIComponent(id)+'/batches'),
  inspectWorkbook:async(file:File)=>request<BankInspection>('/inspect-workbook','POST',{workbookBase64:await workbookBase64(file)}),
  import:async(accountId:string,periodStart:string,periodEnd:string,file:File,newAccountKind?:string)=>request<BankBatch>('/batches','POST',{accountId:accountId||'00000000-0000-0000-0000-000000000000',periodStart,periodEnd,newAccountKind,...(workbookFile(file)?{workbookBase64:await workbookBase64(file)}:{csv:await file.text()}),confirmed:true}),
  transactions:(id:string)=>request<BankRow[]>('/batches/'+encodeURIComponent(id)+'/transactions'),
  review:(id:string,rows:ReviewInput[])=>request<{count:number}>('/batches/'+encodeURIComponent(id)+'/reviews','PUT',{rows,confirmed:true}),
  drafts:()=>request<ManualDraft[]>('/manual-expenses'),
  manual:(draft:ManualDraft)=>request<ManualDraft>('/manual-expenses','POST',{...draft,confirmed:true})
};
