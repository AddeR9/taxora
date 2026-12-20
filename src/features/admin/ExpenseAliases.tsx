import {useEffect,useState} from 'react';

type Types={types:{id:string;name:string}[];links:{id:string;alias:string;target:string}[]};

export function ExpenseAliases({organizations}:{organizations:{id:string;name:string}[]}){
  const [org,select]=useState('');
  return <details className="support-card">
    <summary>Slå ihop lokala kostnadstyper</summary>
    <label>Företag på sidan<select value={org} onChange={e=>select(e.target.value)}>
      <option value="">Välj företag</option>
      {organizations.map(o=><option key={o.id} value={o.id}>{o.name} · {o.id.slice(0,8)}</option>)}
    </select></label>
    {org&&<Editor key={org} org={org}/>}
  </details>;
}

function Editor({org}:{org:string}){
  const path='/api/admin/expense-discovery/'+org+'/aliases';
  const [data,setData]=useState<Types>();
  const [alias,setAlias]=useState('');
  const [target,setTarget]=useState('');
  const [version,refresh]=useState(0);
  const [error,setError]=useState('');
  const [busy,setBusy]=useState(false);
  useEffect(()=>{
    const controller=new AbortController();
    fetch(path,{signal:controller.signal,cache:'no-store'}).then(async r=>{
      if(!r.ok)throw Error();
      const result=await r.json() as Types;
      if(!controller.signal.aborted)setData(result);
    }).catch(()=>{if(!controller.signal.aborted)setError('Kunde inte läsa företagets typer.');});
    return ()=>controller.abort();
  },[path,version]);
  async function change(id?:string){
    if(busy)return;
    setBusy(true);setError('');
    try{
      const csrf=await fetch('/api/auth/csrf',{cache:'no-store'});
      if(!csrf.ok)throw Error();
      const {token}=await csrf.json();
      const result=await fetch(id?path+'/'+id:path,{
        method:id?'DELETE':'POST',headers:{'X-Taxora-CSRF':token,'Content-Type':'application/json'},
        body:id?undefined:JSON.stringify({alias,target})
      });
      if(!result.ok)throw Error();
      setData(undefined);setAlias('');setTarget('');refresh(v=>v+1);
    }catch{setError('Kunde inte ändra kopplingen. Uppdatera sidan.');}
    finally{setBusy(false);}
  }
  const name=(key:string)=>data?.types.find(t=>t.id===key)?.name??'Inaktiv typ';
  const active=data?.types.filter(t=>!data.links.some(l=>l.alias===t.id))??[];
  return <>
    {error&&<p role="alert">{error}</p>}
    {data&&<fieldset disabled={busy}>
      <p>Gäller framtida förslag inom företaget. Sparade dokument behåller sina namn.</p>
      <label>Alternativt namn<select value={alias} onChange={e=>{setAlias(e.target.value);setTarget('');}}>
        <option value="">Välj namn</option>
        {active.filter(t=>!data.links.some(l=>l.target===t.id)).map(t=><option key={t.id} value={t.id}>{t.name}</option>)}
      </select></label>
      <label>Behåll namn<select value={target} onChange={e=>setTarget(e.target.value)}>
        <option value="">Välj namn</option>
        {active.filter(t=>t.id!==alias).map(t=><option key={t.id} value={t.id}>{t.name}</option>)}
      </select></label>
      <button type="button" disabled={!alias||!target} onClick={()=>void change()}>Slå ihop</button>
      {data.links.map(l=><p key={l.id}>{name(l.alias)} → {name(l.target)} <button type="button" onClick={()=>void change(l.id)}>Ångra</button></p>)}
    </fieldset>}
  </>;
}
