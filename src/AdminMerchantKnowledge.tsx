import { useEffect, useState } from 'react';
const categories:Record<string,string>={fuel_or_vehicle_purchase:'Drivmedel / fordonsinköp',charging:'Laddning',car_wash:'Biltvätt',tyres:'Däck',service_or_parts:'Service / reservdelar',parking:'Parkering',inspection:'Besiktning',vehicle_tax_or_fee:'Fordonsskatt / avgift',insurance:'Försäkring',financing:'Finansiering',telephony:'Telefoni',reporting_centre:'Redovisningscentral'};
type Rule={alias:string;category:string;version:number;active:boolean;actorId:string;createdAt:string};
type Data={items:Rule[];builtIn:{alias:string;category:string}[]};
export function AdminMerchantKnowledge(){
  const [data,setData]=useState<Data|null>(null);
  const [alias,setAlias]=useState('');
  const [category,setCategory]=useState('car_wash');
  const [version,setVersion]=useState(0);
  const [confirmed,setConfirmed]=useState(false);
  const [busy,setBusy]=useState(false);
  const [error,setError]=useState('');
  const [feedback,setFeedback]=useState('');
  const [history,setHistory]=useState<Rule[]|null>(null);
  async function load(){
    const r=await fetch('/api/admin/merchant-knowledge',{credentials:'include',cache:'no-store'});
    if(!r.ok)throw Error('Kunde inte hämta leverantörskunskapen.');
    setData(await r.json());
  }
  useEffect(()=>{void load().catch(e=>setError(String(e.message)));},[]);
  const reset=()=>{setAlias('');setCategory('car_wash');setVersion(0);setConfirmed(false);};
  async function save(active:boolean,rule?:Rule){
    if(!confirmed && !rule)return;
    if(rule && !window.confirm('Återkalla regeln för samtliga företagare?'))return;
    setBusy(true);setError('');setFeedback('');
    try{
      const csrf=await fetch('/api/auth/csrf',{credentials:'include',cache:'no-store'});
      if(!csrf.ok)throw Error('Sessionen behöver förnyas.');
      const {token}=await csrf.json();
      const r=await fetch('/api/admin/merchant-knowledge',{method:'POST',credentials:'include',headers:{'Content-Type':'application/json','X-Taxora-CSRF':token},body:JSON.stringify({alias:rule?.alias??alias,category:rule?.category??category,expectedVersion:rule?.version??version,active,confirmed:true})});
      if(!r.ok){const body=await r.json().catch(()=>({}));throw Error(body.message??'Kunde inte spara regeln.');}
      reset();setHistory(null);setFeedback(active?'Regeln är godkänd för alla företagare.':'Regeln är återkallad.');await load();
    }catch(e){setError(e instanceof Error?e.message:'Ett fel inträffade.');}finally{setBusy(false);}
  }
  async function showHistory(rule:Rule){
    setError('');setHistory(null);
    try{const r=await fetch('/api/admin/merchant-knowledge/history?alias='+encodeURIComponent(rule.alias),{credentials:'include',cache:'no-store'});if(!r.ok)throw Error('Kunde inte hämta historiken.');setHistory(await r.json());}catch(e){setError(e instanceof Error?e.message:'Ett fel inträffade.');}
  }
  return <div className="taxora-admin-dashboard">
    <p>Godkänd kunskap ger kategoriförslag för bankutgifter hos alla företagare. Ingen automatisk kontering eller privat-/företagsbedömning.</p>
    {error&&<p role="alert" className="taxora-admin-error">{error}</p>}
    {feedback&&<p role="status">{feedback}</p>}
    {!data?<p role="status">Ingen lista tillgänglig ännu.</p>:<>
    <section className="taxora-admin-panel">
      <h2>{version?'Ändra gemensam regel':'Godkänn ny leverantörsregel'}</h2>
      <form className="taxora-admin-search" onSubmit={e=>{e.preventDefault();void save(true);}}>
        <label>Offentligt leverantörsnamn<input required maxLength={80} value={alias} readOnly={version>0} onChange={e=>{setAlias(e.target.value);setConfirmed(false);}} placeholder="Exempel: Exempel Biltvätt"/></label>
        <label>Kategori<select value={category} onChange={e=>{setCategory(e.target.value);setConfirmed(false);}}>{Object.entries(categories).map(([key,label])=><option key={key} value={key}>{label}</option>)}</select></label>
        <label><input type="checkbox" checked={confirmed} onChange={e=>setConfirmed(e.target.checked)}/> Jag har kontrollerat att namnet är offentligt och regeln gäller alla företagare. Inga kunduppgifter.</label>
        <button type="submit" disabled={busy||!confirmed||!alias.trim()}>Godkänn för alla företagare</button>
        {version>0&&<button type="button" onClick={reset}>Avbryt ändring</button>}
      </form>
      <p className="taxora-admin-muted">Exakt normaliserad namnmatchning. Befintliga grundregler och individuella beslut påverkas inte.</p>
    </section>
    <section className="taxora-admin-panel"><h2>Gemensamma regler ({data.items.filter(r=>r.active).length} aktiva)</h2>
      {!data.items.length?<p>Inga nya regler ännu.</p>:<div className="taxora-admin-scroll"><table><thead><tr><th>Leverantör</th><th>Kategori</th><th>Status</th><th>Åtgärd</th></tr></thead><tbody>{data.items.map(r=><tr key={r.alias}><td>{r.alias}</td><td>{categories[r.category]}</td><td>{r.active?'Godkänd':'Återkallad'} · v{r.version}</td><td><button type="button" disabled={busy} onClick={()=>{setAlias(r.alias);setCategory(r.category);setVersion(r.version);setConfirmed(false);}}>Ändra</button> <button type="button" disabled={busy||!r.active} onClick={()=>void save(false,r)}>Återkalla</button> <button type="button" onClick={()=>void showHistory(r)}>Historik</button></td></tr>)}</tbody></table></div>}
    </section>
    {history&&<section className="taxora-admin-panel"><h2>Regelhistorik: {history[0]?.alias}</h2><button type="button" onClick={()=>setHistory(null)}>Stäng historik</button>{history.map(r=><p key={r.version}>v{r.version} · {r.active?'Godkänd':'Återkallad'} · {categories[r.category]} · {new Date(r.createdAt).toLocaleString('sv-SE')} · Admin-ID {r.actorId}</p>)}</section>}
    <section className="taxora-admin-panel"><h2>Inbyggda grundregler ({data.builtIn.length})</h2><details><summary>Visa befintlig leverantörskunskap</summary><div className="taxora-admin-scroll"><table><thead><tr><th>Leverantör</th><th>Kategori</th></tr></thead><tbody>{data.builtIn.map(r=><tr key={r.alias}><td>{r.alias}</td><td>{categories[r.category]}</td></tr>)}</tbody></table></div></details></section>
    </>}
  </div>;
}
