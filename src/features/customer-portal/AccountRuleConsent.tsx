import {useEffect,useState} from 'react';

type Consent = {id:string|null; enabled:boolean};
const url='/api/account-rule-consent';

export function AccountRuleConsent(){
  const [choice,setChoice]=useState<Consent>();
  const [busy,setBusy]=useState(false);
  const [failed,setFailed]=useState(false);
  useEffect(()=>{
    const controller=new AbortController();
    fetch(url,{cache:'no-store',signal:controller.signal})
      .then(async r=>{if(r.ok && r.headers.get('content-type')?.includes('application/json')) setChoice(await r.json());})
      .catch(()=>{if(!controller.signal.aborted)setFailed(true);});
    return ()=>controller.abort();
  },[]);
  async function change(enabled:boolean){
    if(!choice || busy)return;
    setBusy(true);
    setFailed(false);
    try{
      const csrf=await fetch('/api/auth/csrf',{cache:'no-store'});
      if(!csrf.ok)throw Error();
      const {token}=await csrf.json();
      const result=await fetch(url,{method:'PUT',headers:{'X-Taxora-CSRF':token,'Content-Type':'application/json'},
        body:JSON.stringify({previous:choice.id,enabled})});
      if(!result.ok)throw Error();
      setChoice(await result.json());
    }catch{setFailed(true);}
    finally{setBusy(false);}
  }
  return <section>
    {choice && <><label><input type="checkbox" checked={choice.enabled} disabled={busy}
      onChange={e=>void change(e.target.checked)}/> Använd godkända delade kontoregler i skuggläget</label>
      <p>Gäller även framtida godkända versioner. Du kan stänga av när som helst. Inget bokförs automatiskt.</p></>}
    {failed && <p role="alert">Kunde inte bekräfta inställningen. Ladda om sidan.</p>}
  </section>;
}
