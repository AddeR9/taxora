export type BankIntakeItem={id:string;extension:string;revision:string;createdAt:string;resolvedAt:string|null};
export type BankIntakeStatus={enabled:boolean;pending:number;resolved:number;items:BankIntakeItem[]};
export type BankIntakeReceipt={id:string;alreadyPresent:boolean;imported?:boolean;duplicate?:boolean};
export async function intakeRequest<T>(path:string,method='GET',body?:unknown,timeoutMs?:number):Promise<T>{
  const headers:Record<string,string>={};
  if(method!=='GET'){
    const csrf=await fetch('/api/auth/csrf',{credentials:'include',cache:'no-store'});
    if(!csrf.ok)throw Error('Kunde inte verifiera sessionen.');
    headers['X-Taxora-CSRF']=(await csrf.json()).token;
    if(!(body instanceof FormData))headers['Content-Type']='application/json';
  }
  const controller=timeoutMs?new AbortController():undefined;
  const timer=controller?window.setTimeout(()=>controller.abort(),timeoutMs):undefined;
  let response:Response;
  try{
    response=await fetch(path,{method,headers,credentials:'include',cache:'no-store',signal:controller?.signal,
      body:body instanceof FormData?body:body===undefined?undefined:JSON.stringify(body)});
  }catch(e){
    if(controller?.signal.aborted)throw Error('Det tog för lång tid. Fortsätt manuellt nedan.');
    throw e;
  }finally{if(timer)window.clearTimeout(timer);}
  if(!response.ok){let msg='Åtgärden kunde inte genomföras. Uppdatera och försök igen.';
    try{const json=await response.json();if(typeof json.message==='string')msg=json.message;}catch{/* non-JSON */}
    throw Error(msg);
  }
  return response.json() as Promise<T>;
}
export const bankIntake={
  status:()=>intakeRequest<BankIntakeStatus>('/api/bank-intake'),
  withdraw:(id:string,revision:string)=>intakeRequest<{withdrawn:boolean}>('/api/bank-intake/'+encodeURIComponent(id)+'/withdraw','POST',{revision}),
  receive:(file:File)=>{const form=new FormData();form.append('file',file);return intakeRequest<BankIntakeReceipt>('/api/bank-intake','POST',form);}
};
