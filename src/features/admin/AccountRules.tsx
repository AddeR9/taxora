import {useEffect,useState} from 'react';

type Rule = {id:string;company:string|null;name:string;version:number;state:'draft'|'approved'|'rejected'|'revoked';
  support:string;source:string|null;url:string|null;start:string|null;end:string|null};
type Support = {companies:number;total:number;counts:Record<string,number>;
  examples:{document:string;revision:string;account:string}[]|null};
const url='/api/admin/account-rules';
const statuses={draft:'Utkast',approved:'Godkänd',rejected:'Avslagen',revoked:'Återkallad'};

export function AccountRules(){
  const [rows,setRows]=useState<Rule[]>([]);
  const [busy,setBusy]=useState(true);
  const [error,setError]=useState('');
  async function load(signal?:AbortSignal){
    const res=await fetch(url,{cache:'no-store',signal});
    if(res.status===404){setError('Kontoregler är avstängda.');return;}
    if(!res.ok)throw Error();
    const data=await res.json();
    if(!signal?.aborted)setRows(data);
  }
  useEffect(()=>{
    const controller=new AbortController();
    load(controller.signal).catch(()=>{if(!controller.signal.aborted)setError('Kunde inte läsa kontoregler.');})
      .finally(()=>{if(!controller.signal.aborted)setBusy(false);});
    return ()=>controller.abort();
  },[]);
  async function save(action:string,id='00000000-0000-0000-0000-000000000000',form?:FormData){
    setBusy(true);
    setError('');
    try{
      const csrf=await fetch('/api/auth/csrf',{cache:'no-store'});
      if(!csrf.ok)throw Error();
      const {token}=await csrf.json();
      const approve=action==='approve';
      const res=await fetch(url,{method:'POST',headers:{'X-Taxora-CSRF':token,'Content-Type':'application/json'},
        body:JSON.stringify({action,id,source:form?.get('source')??'',url:approve?form?.get('url'):null,
          start:approve?form?.get('start'):null,end:approve?form?.get('end'):null})});
      if(!res.ok)throw Error();
      await load();
    }catch{setError('Kunde inte bekräfta ändringen. Uppdatera sidan och kontrollera underlag, källa och överlappande datum.');}
    finally{setBusy(false);}
  }
  return <section className="taxora-admin-panel">
    <p>Endast skuggmätning. Minst tre granskade underlag krävs för ett utkast.</p>
    <button type="button" disabled={busy} onClick={()=>void save('refresh')}>Ta fram utkast</button>
    {error && <p role="alert">{error}</p>}
    {!busy && !error && !rows.length && <p>Inga kontoregler ännu.</p>}
    {rows.map(r=>{
      const support:Support=JSON.parse(r.support);
      const counts=Object.entries(support.counts);
      const draft=r.state==='draft';
      return <article key={r.id}>
        <h2>{r.name} · {r.company??'Delad'} · v{r.version}</h2>
        <p>{statuses[r.state]} · {support.total} godkännanden från {support.companies} företag</p>
        <p>{counts.map(([account,n])=>'Konto '+account+' ('+n+')').join(' · ')}</p>
        {support.examples && <details><summary>Visa underlag</summary><ul>
          {support.examples.map(e=><li key={e.document}>{e.account} · {e.document} · revision {e.revision}</li>)}
        </ul></details>}
        {r.source && <p>{r.source} {r.url && <a href={r.url} target="_blank" rel="noreferrer">Källa</a>} {r.start} {r.end && 'till före '+r.end}</p>}
        {draft && counts.length!==1 && <p>Flera konton förekommer. Utkastet kan inte godkännas.</p>}
        {(draft || r.state==='approved') && <form onSubmit={e=>{
          e.preventDefault();
          const action=(e.nativeEvent as SubmitEvent).submitter?.getAttribute('value');
          if(action)void save(action,r.id,new FormData(e.currentTarget));
        }}>
          <fieldset disabled={busy}>
            <label>Källa eller motivering <input name="source" required maxLength={600}/></label>
            {draft && counts.length===1 && <>
              <label>Källänk <input name="url" type="url" placeholder="https://" maxLength={1000}/></label>
              <label>Från och med <input type="date" name="start"/></label>
              <label>Fram till (exklusive) <input type="date" name="end"/></label>
              <button type="submit" value="approve">Godkänn konto {counts[0][0]}</button>
            </>}
            <button type="submit" value={draft?'reject':'revoke'}>{draft?'Avslå':'Återkalla'}</button>
          </fieldset>
        </form>}
      </article>;
    })}
  </section>;
}
