export type BusinessLoan={id:string;label:string;lender:string;referenceSuffix:string|null;vehicleId?:string|null;revision:string;createdAt:string;archivedAt:string|null};
const base='/api/business-loans';
async function checked(response:Response){
  if(response.ok)return response;
  let message='Lånet kunde inte hanteras. Försök igen.';
  try{const body=await response.json();if(typeof body.message==='string')message=body.message;}catch{/* non-JSON */}
  throw new Error(message);
}
async function write(path:string,method:string,body:object):Promise<BusinessLoan>{
  const csrf=await checked(await fetch('/api/auth/csrf',{credentials:'include',cache:'no-store'}));
  const {token}=await csrf.json() as {token:string};
  const response=await checked(await fetch(base+path,{method,credentials:'include',cache:'no-store',headers:{'X-Taxora-CSRF':token,'Content-Type':'application/json'},body:JSON.stringify(body)}));
  return response.json();
}
export async function listBusinessLoans():Promise<BusinessLoan[]>{
  const response=await checked(await fetch(base,{credentials:'include',cache:'no-store'}));
  return response.json();
}
export const createBusinessLoan=(input:{label:string;lender:string;referenceSuffix:string|null;confirmed:boolean})=>write('','POST',input);
export const archiveBusinessLoan=(id:string,revision:string)=>write('/'+encodeURIComponent(id)+'/archive','PUT',{revision,confirmed:true});

export type LoanNotice={documentId:string;documentDate:string;principal:number;interest:number;fees:number;rounding:number;reportedBalance:number|null;balanceBasis:string|null;expectedBefore:number|null;expectedAfter:number|null;comparison:'first'|'unknown'|'multiple'|'gap'|'consistent'|'difference';difference:number|null};
export type LoanHistory={notices:LoanNotice[]};
export async function getLoanHistory(id:string):Promise<LoanHistory>{
  const response=await checked(await fetch(base+'/'+encodeURIComponent(id)+'/history',{credentials:'include',cache:'no-store'}));
  return response.json();
}
