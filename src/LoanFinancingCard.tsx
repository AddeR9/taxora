import { useState } from 'react';
import type { DraftDocument } from './AccountingDocuments';
import type { FinancingView } from './accountingDocumentsApi';
import { formatDocumentAmount } from './costSummary';

export function LoanFinancingCard({doc,busy,onConfirm}:{doc:DraftDocument;busy:boolean;onConfirm:(id:string,revision:string,registerLoan?:boolean,registerVehicle?:boolean)=>Promise<{revision:string;financing:FinancingView}>}){
  const [open,setOpen]=useState(false);
  const [registerVehicle,setRegisterVehicle]=useState(true);
  const [register,setRegister]=useState(true);
  const [checked,setChecked]=useState(false);
  const [pending,setPending]=useState(false);
  const [error,setError]=useState('');
  const financing=doc.financing;
  if(!financing)return null;
  const b=financing.breakdown, money=(n:number)=>formatDocumentAmount(n,'SEK');
  const proposal=financing.proposal;
  const canRegister=!!proposal&&!financing.loanId;
  async function save(){
    if(!doc.revision||!checked||busy||pending)return;
    setPending(true);setError('');
    try{await onConfirm(doc.id,doc.revision,canRegister&&register,canRegister&&register&&registerVehicle&&!!proposal?.vehicleRegistration);setOpen(false);}
    catch(e){setError(e instanceof Error?e.message:'Bekräftelsen kunde inte sparas. Uppdatera sidan och försök igen.');}
    finally{setPending(false);}
  }
  return <div className="taxora-expense-preview taxora-financing">
    <button type="button" className="taxora-doc-link" aria-expanded={open} disabled={busy||pending} onClick={()=>setOpen(!open)}>{open?'Dölj låneavi':canRegister?'Kontrollera låneavi och registrera lån':financing.confirmed?'Visa bekräftad låneavi':'Kontrollera låneavi'}</button>
    <div className="taxora-financing-summary"><span>Amortering <strong>{money(b.principal)}</strong></span><span>Ränta och avgifter <strong>{money(b.costAmount)}</strong></span></div>
    {!financing.confirmed&&<small>Bekräfta att lånet tillhör företaget för att ta med kostnadsdelen.</small>}
    {open&&<div className="taxora-expense-panel">
      <strong>Fördelning av låneavin</strong>
      <dl><div><dt>Amortering (minskar skulden)</dt><dd>{money(b.principal)}</dd></div><div><dt>Ränta</dt><dd>{money(b.interest)}</dd></div><div><dt>Avgifter</dt><dd>{money(b.fees)}</dd></div><div><dt>Avrundning</dt><dd>{money(b.rounding)}</dd></div><div><dt>Totalt</dt><dd>{money(b.total)}</dd></div></dl>
      <a href={'/api/accounting-documents/'+encodeURIComponent(doc.id)+'/original'} target="_blank" rel="noreferrer">Visa original</a>
      {proposal&&<div className="taxora-expense-panel">
        <strong>{financing.loanId?'Registrerat lån':'Identifierat finansieringsavtal'}</strong>
        <dl><div><dt>Långivare</dt><dd>{proposal.lender}</dd></div><div><dt>Avtal</dt><dd>…{proposal.referenceSuffix}</dd></div>
        {proposal.vehicleModel&&<div><dt>Fordon</dt><dd>{proposal.vehicleModel}</dd></div>}
        {proposal.vehicleRegistration&&<div><dt>Registreringsnummer</dt><dd>{proposal.vehicleRegistration}</dd></div>}
        {proposal.reportedBalance!=null&&<div><dt>Angiven kapitalskuld</dt><dd>{money(proposal.reportedBalance)}</dd></div>}</dl>
        {proposal.reportedBalance!=null&&<small>{proposal.balanceBasis==='after_payment'?'Enligt avin efter betalning.':proposal.balanceBasis==='before_payment'?'Enligt avin före betalning.':'Tidpunkt för skuldbeloppet är inte fastställd.'} Inte ett avstämt saldo.</small>}
        {canRegister&&<label className="taxora-expense-confirm"><input type="checkbox" checked={register} disabled={busy||pending} onChange={e=>{setRegister(e.target.checked);setChecked(false);}}/>Registrera detta företagslån: {proposal.label}</label>}
        {canRegister&&register&&proposal.vehicleRegistration&&<label className="taxora-expense-confirm"><input type="checkbox" checked={registerVehicle} disabled={busy||pending} onChange={e=>{setRegisterVehicle(e.target.checked);setChecked(false);}}/>Registrera eller återanvänd fordon {proposal.vehicleRegistration} och koppla till lånet</label>}
      </div>}
      {financing.confirmed&&(!canRegister||!register)?<small role="status">Bekräftad fördelning · ej bokförd eller avstämd mot betalning.</small>:<>
        <label className="taxora-expense-confirm"><input type="checkbox" checked={checked} disabled={busy||pending} onChange={e=>setChecked(e.target.checked)}/>Jag har kontrollerat originalet. Lånet och samtliga avgifter tillhör företaget, beloppen stämmer och det finns ingen moms att dra av.</label>
        <button type="button" className="taxora-doc-primary" disabled={!checked||!doc.revision||busy||pending} onClick={()=>void save()}>{pending?'Sparar …':canRegister&&register?'Bekräfta och registrera lån':'Bekräfta låneavi'}</button>
        <small>Bekräfta inte om lånet är privat, blandat eller om avgifter eller moms är osäkra. Ingen kontering eller betalning görs här.</small>
      </>}
      {error&&<p role="alert">{error}</p>}
    </div>}
  </div>;
}
