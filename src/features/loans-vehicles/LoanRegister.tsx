import { LoanHistoryCard } from '@/features/loans-vehicles/LoanHistoryCard';
import { useEffect,useState } from 'react';
import { listBusinessLoans,createBusinessLoan,archiveBusinessLoan } from '@/features/loans-vehicles/loanRegisterApi';
import type { BusinessLoan } from '@/features/loans-vehicles/loanRegisterApi';

export function LoanRegister(){
  const [loans,setLoans]=useState<BusinessLoan[]>([]);
  const [loading,setLoading]=useState(true),[busy,setBusy]=useState(false),[error,setError]=useState('');
  const [form,setForm]=useState(false),[label,setLabel]=useState(''),[lender,setLender]=useState(''),[suffix,setSuffix]=useState(''),[confirmed,setConfirmed]=useState(false);
  const [archive,setArchive]=useState<string|null>(null),[showArchived,setShowArchived]=useState(false);
  useEffect(()=>{
    let active=true;
    listBusinessLoans().then(rows=>{if(active)setLoans(rows);}).catch(()=>{if(active)setError('Lånen kunde inte hämtas. Öppna menyn igen.');})
      .finally(()=>{if(active)setLoading(false);});
    return()=>{active=false;};
  },[]);
  const activeLoans=loans.filter(l=>!l.archivedAt),archivedLoans=loans.filter(l=>l.archivedAt);
  async function save(){
    if(busy||!confirmed||!label.trim()||!lender.trim()||(suffix!==''&&!/^\d{4}$/.test(suffix)))return;
    setBusy(true);setError('');
    try{
      const loan=await createBusinessLoan({label,lender,referenceSuffix:suffix||null,confirmed:true});
      setLoans(old=>[...old,loan]);setForm(false);setLabel('');setLender('');setSuffix('');setConfirmed(false);
    }catch(e){setError(e instanceof Error?e.message:'Lånet kunde inte sparas.');}
    finally{setBusy(false);}
  }
  async function archiveLoan(loan:BusinessLoan){
    if(busy||archive!==loan.id)return;
    setBusy(true);setError('');
    try{const row=await archiveBusinessLoan(loan.id,loan.revision);setLoans(old=>old.map(l=>l.id===row.id?row:l));setArchive(null);}
    catch(e){setError(e instanceof Error?e.message:'Lånet kunde inte arkiveras.');}
    finally{setBusy(false);}
  }
  return <section className="taxora-loan-register">
    <p>Företagets lån och kapitalskuld enligt kopplade avier. Beloppen är inte avstämda mot bankbetalningar.</p>
    {loading&&<p role="status">Hämtar lån …</p>}
    {error&&<p role="alert" className="taxora-loan-error">{error}</p>}
    {!loading&&activeLoans.length===0&&<p className="taxora-loan-empty">Inga aktiva lån registrerade.</p>}
    {activeLoans.map(loan=><article key={loan.id} className="taxora-loan-row">
      <strong>{loan.label}</strong><small>{loan.lender}{loan.vehicleId?' · Fordon kopplat':''}{loan.referenceSuffix?' · Avtal …'+loan.referenceSuffix:''}</small>
      <LoanHistoryCard loanId={loan.id}/>
      {archive===loan.id?<><small>Arkivera lånet? Historiken sparas. Det innebär inte att skulden är betald.</small>
        <div className="taxora-loan-actions"><button type="button" className="taxora-doc-link" disabled={busy} onClick={()=>setArchive(null)}>Avbryt</button><button type="button" className="taxora-doc-primary" disabled={busy} onClick={()=>void archiveLoan(loan)}>Arkivera</button></div></>:<button type="button" className="taxora-doc-link" disabled={busy} onClick={()=>setArchive(loan.id)}>Arkivera lån</button>}
    </article>)}
    {!form?<button className="taxora-doc-primary" type="button" disabled={loading||busy} onClick={()=>setForm(true)}>＋ Lägg till lån</button>:
    <form className="taxora-expense-panel" onSubmit={e=>{e.preventDefault();void save();}}>
      <strong>Nytt företagslån</strong>
      <label>Namn på lånet<input type="text" maxLength={100} required placeholder="T.ex. Billån 1" value={label} disabled={busy} onChange={e=>{setLabel(e.target.value);setConfirmed(false);}}/></label>
      <label>Långivare<input type="text" maxLength={160} required value={lender} disabled={busy} onChange={e=>{setLender(e.target.value);setConfirmed(false);}}/></label>
      <label>Avtalsnummer – sista fyra siffrorna (frivilligt)<input type="text" inputMode="numeric" maxLength={4} pattern="[0-9]{4}" value={suffix} disabled={busy} onChange={e=>{setSuffix(e.target.value);setConfirmed(false);}}/></label>
      <small>Ange inte fullständiga avtalsnummer, personnummer eller bankkonton.</small>
      <label className="taxora-expense-confirm"><input type="checkbox" checked={confirmed} disabled={busy} onChange={e=>setConfirmed(e.target.checked)}/>Jag bekräftar att lånet tillhör företaget.</label>
      <div className="taxora-loan-actions"><button type="button" className="taxora-doc-link" disabled={busy} onClick={()=>{setForm(false);setConfirmed(false);}}>Avbryt</button><button type="submit" className="taxora-doc-primary" disabled={busy||!confirmed||!label.trim()||!lender.trim()||!!suffix&&!/^\d{4}$/.test(suffix)}>{busy?'Sparar …':'Spara lån'}</button></div>
    </form>}
    {archivedLoans.length>0&&<><button type="button" className="taxora-doc-link" aria-expanded={showArchived} onClick={()=>setShowArchived(!showArchived)}>Arkiverade lån ({archivedLoans.length})</button>{showArchived&&archivedLoans.map(loan=><article key={loan.id} className="taxora-loan-row"><strong>{loan.label}</strong><small>{loan.lender} · Arkiverat</small><LoanHistoryCard loanId={loan.id}/></article>)}</>}
  </section>;
}
