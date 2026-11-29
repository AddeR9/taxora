export type BusinessVehicle={id:string;registration:string;model:string|null;createdAt:string};
const base='/api/business-vehicles';
async function checked(response:Response){
  if(response.ok)return response;
  let message='Fordonet kunde inte hanteras. Försök igen.';
  try{const body=await response.json();if(typeof body.message==='string')message=body.message;}catch{/* non-JSON */}
  throw new Error(message);
}
export async function listBusinessVehicles():Promise<BusinessVehicle[]>{
  const response=await checked(await fetch(base,{credentials:'include',cache:'no-store'}));
  return response.json();
}
export async function createBusinessVehicle(registration:string,model:string):Promise<BusinessVehicle>{
  const csrf=await checked(await fetch('/api/auth/csrf',{credentials:'include',cache:'no-store'}));
  const {token}=await csrf.json() as {token:string};
  const response=await checked(await fetch(base,{method:'POST',credentials:'include',cache:'no-store',headers:{'X-Taxora-CSRF':token,'Content-Type':'application/json'},body:JSON.stringify({registration,model,confirmed:true})}));
  return response.json();
}
