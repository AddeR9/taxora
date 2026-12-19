import {useEffect,useState} from 'react';

type Data={candidates:{candidate:string;companies:number}[];active:{id:string;label:string;phrase:string}[]};
const path='/api/admin/expense-patterns';

export function SharedExpensePatterns(){
  const [data,setData]=useState<Data>();
  const [candidate,select]=useState('');
  const [label,setLabel]=useState('');
  const [phrase,setPhrase]=useState('');
  const [checked,confirm]=useState(false);
  const [busy,setBusy]=useState(false);
  const [error,setError]=useState('');
  const [version,refresh]=useState(0);
  useEffect(()=>{
    const controller=new AbortController();
    fetch(path,{signal:controller.signal,cache:'no-store'}).then(async r=>{
      if(!r.ok)throw Error();
      const result=await r.json() as Data;
      if(!controller.signal.aborted)setData(result);
    }).catch(()=>{if(!controller.signal.aborted)setError('Kunde inte läsa delade mönster.');});
    return ()=>controller.abort();
  },[version]);
  async function change(id?:string){
    if(busy)return;
    setBusy(true);setError('');
    try{
      const csrf=await fetch('/api/auth/csrf',{cache:'no-store'});
      if(!csrf.ok)throw Error();
      const {token}=await csrf.json();
      const response=await fetch(id?path+'/'+id:path,{
        method:id?'DELETE':'POST',headers:{'X-Taxora-CSRF':token,'Content-Type':'application/json'},
        body:id?undefined:JSON.stringify({candidate,label:label.trim(),phrase:phrase.trim(),anonymized:checked})
      });
      if(!response.ok)throw Error();
      select('');setLabel('');setPhrase('');confirm(false);refresh(v=>v+1);
    }catch{setError('Kunde inte spara. Kontrollera namn, dubbletter och behörighet.');}
    finally{setBusy(false);}
  }
  return <details className="support-card">
    <summary>Gemensamma kostnadstyper · {data?.active.length??0} aktiva</summary>
    {error&&<p role="alert">{error}</p>}
    {data&&<><p>Minst två företag med olika användare måste ha valt samma namn. Skriv en ny, allmän beskrivning för delning.</p>
      <fieldset disabled={busy}>
        <label>Underlag för granskning<select value={candidate} onChange={e=>{select(e.target.value);confirm(false);setLabel('');setPhrase('');}}>
          <option value="">Välj kandidat</option>
          {data.candidates.map(c=><option key={c.candidate} value={c.candidate}>{c.candidate} · {c.companies} företag</option>)}
        </select></label>
        {candidate&&<><label>Gemensam benämning<input maxLength={64} value={label} onChange={e=>{setLabel(e.target.value);confirm(false);}}/></label>
          <label>Exakt köpbeskrivning<input maxLength={64} value={phrase} onChange={e=>{setPhrase(e.target.value);confirm(false);}}/></label>
          <label><input type="checkbox" checked={checked} onChange={e=>confirm(e.target.checked)}/> Jag har kontrollerat att båda texterna är allmänna och fria från kund-, person- och leverantörsuppgifter.</label>
          <button type="button" disabled={!checked||!label.trim()||!phrase.trim()} onClick={()=>void change()}>Publicera för alla företag</button></>}
      </fieldset>
      {data.active.map(x=><p key={x.id}>{x.phrase} → {x.label} <button type="button" disabled={busy} onClick={()=>void change(x.id)}>Återkalla</button></p>)}
    </>}
  </details>;
}
