export type BankAccount={id:string;label:string;kind:string};
export type BankBatch={id:string;accountId:string;periodStart:string;periodEnd:string;rowCount:number;alreadyImported?:boolean};
export type Review={version:number;decision:string;category:string|null;businessAmount:number|null};
export type BankRow={id:string;rowNumber:number;bookingDate:string;description:string;amount:number;suggestion:{queue:string;category:string|null};review:Review};
export type ReviewInput=Review&{transactionId:string};
export type ManualDraft={id:string;expenseDate:string;merchant:string;amount:number;category:string;payment:string;documentId:string|null;note:string|null};
const base='/api/bank-import';
const messages:Record<string,string>={overlapping_period_review:'Perioden överlappar ett annat kontoutdrag. Välj en period som inte redan importerats.',unsupported_header:'Filens rubriker stöds inte. Använd date;description;amount.',account_label_exists:'Kontot finns redan. Välj det i listan.',review_changed:'Transaktionen har ändrats. Ladda om listan innan du försöker igen.',invalid_review:'Kontrollera kategori och företagsbelopp.',draft_changed:'Utkastet har redan sparats eller ändrats. Ladda om listan.'};
async function request<T>(path:string,method='GET',body?:unknown):Promise<T>{
  const headers:Record<string,string>={};
  if(method!=='GET'){
    const csrf=await fetch('/api/auth/csrf',{credentials:'include',cache:'no-store'});
    if(!csrf.ok)throw new Error('Kunde inte verifiera sessionen.');
    headers['X-Taxora-CSRF']=(await csrf.json()).token;
    headers['Content-Type']='application/json';
  }
  const response=await fetch(base+path,{method,headers,credentials:'include',cache:'no-store',body:body===undefined?undefined:JSON.stringify(body)});
  if(!response.ok){let code='';try{code=(await response.json()).code||'';}catch{/* non-JSON */}throw new Error(messages[code]||'Kunde inte spara eller hämta uppgifterna. Kontrollera dina val och försök igen.');}
  return response.json() as Promise<T>;
}
export const bankApi={
  accounts:()=>request<BankAccount[]>('/accounts'),
  createAccount:(label:string,kind:string)=>request<BankAccount>('/accounts','POST',{label,kind,confirmed:true}),
  batches:(id:string)=>request<BankBatch[]>('/accounts/'+encodeURIComponent(id)+'/batches'),
  import:(accountId:string,periodStart:string,periodEnd:string,csv:string)=>request<BankBatch>('/batches','POST',{accountId,periodStart,periodEnd,csv,confirmed:true}),
  transactions:(id:string)=>request<BankRow[]>('/batches/'+encodeURIComponent(id)+'/transactions'),
  review:(id:string,rows:ReviewInput[])=>request<{count:number}>('/batches/'+encodeURIComponent(id)+'/reviews','PUT',{rows,confirmed:true}),
  drafts:()=>request<ManualDraft[]>('/manual-expenses'),
  manual:(draft:ManualDraft)=>request<ManualDraft>('/manual-expenses','POST',{...draft,confirmed:true})
};
