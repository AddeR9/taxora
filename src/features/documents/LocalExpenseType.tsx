import {useState} from 'react';

export type Discovery = {
  state:string; description:string|null; name:string|null; evidence:string|null; parent:string|null; editable:boolean;
};

const labels:Record<string,string> = {
  new_category:'Ny kostnadstyp', matched:'Förslag från tidigare rättelse', reviewed:'Sparad för företaget',
  ambiguous:'Flera möjliga tolkningar', insufficient_evidence:'Uppgifter saknas', dismissed:'Förslag borttaget'
};

export function LocalExpenseType({value,busy,save,admin=false}:{
  value:Discovery; busy:boolean; save:(name:string|null)=>Promise<void>; admin?:boolean;
}){
  const [name,setName]=useState(value.name??value.description??'');
  const [pending,setPending]=useState(false);
  const [error,setError]=useState('');
  async function submit(next:string|null){
    if(pending||busy)return;
    setPending(true);setError('');
    try{await save(next);}
    catch{setError('Kunde inte spara. Uppdatera underlaget och kontrollera att det går att ändra.');}
    finally{setPending(false);}
  }
  return <details className="taxora-document-assessment" open={admin||undefined}>
    <summary>{labels[value.state]}{value.name?' · '+value.name:''}</summary>
    {value.evidence&&<p>Underlagets text enligt AI · {value.evidence}</p>}
    {value.editable&&<div className="taxora-doc-edit">
      <label>Kostnadstyp för företaget<input maxLength={64} disabled={busy||pending} value={name}
        onChange={e=>setName(e.target.value)}/></label>
      <small>Ange ett allmänt namn utan personuppgifter. Påverkar framtida förslag, aldrig konto eller moms.</small>
      <button type="button" className="taxora-doc-primary" disabled={busy||pending||!/^[-\p{L} &/()]{3,64}$/u.test(name.trim())||(value.state==='reviewed'&&value.name===name.trim())}
        onClick={()=>void submit(name.trim())}>Spara för företaget</button>
    </div>}
    {(admin||value.editable)&&value.state!=='dismissed'&&<button type="button" disabled={busy||pending}
      onClick={()=>void submit(null)}>{value.state==='reviewed'?'Sluta återanvända':'Avvisa förslag'}</button>}
    {error&&<p role="alert">{error}</p>}
  </details>;
}
