import { useState } from 'react';
import type { DraftDocument } from './AccountingDocuments';
import type { FinancingView } from './accountingDocumentsApi';
import { formatDocumentAmount } from './costSummary';

export function LoanFinancingCard({doc,busy,onConfirm}:{doc:DraftDocument;busy:boolean;onConfirm:(id:string,revision:string)=>Promise<{revision:string;financing:FinancingView}>}){
  const [open,setOpen]=useState(false);
  const [checked,setChecked]=useState(false);
  const [pending,setPending]=useState(false);
  const [error,setError]=useState('');
  const financing=doc.financing;
  if(!financing)return null;
  const b=financing.breakdown, money=(n:number)=>formatDocumentAmount(n,'SEK');
  async function save(){
    if(!doc.revision||!checked||busy||pending)return;
    setPending(true);setError('');
    try{await onConfirm(doc.id,doc.revision);setOpen(false);}
    catch{setError('Bekräftelsen kunde inte sparas. Uppdatera sidan och försök igen.');}
    finally{setPending(false);}
  }
  return <div className="taxora-expense-preview taxora-financing">
    <button type="button" className="taxora-doc-link" aria-expanded={open} disabled={busy||pending} onClick={()=>setOpen(!open)}>{open?'Dölj låneavi':financing.confirmed?'Visa bekräftad låneavi':'Kontrollera låneavi'}</button>
    <div className="taxora-financing-summary"><span>Amortering <strong>{money(b.principal)}</strong></span><span>Ränta och avgifter <strong>{money(b.costAmount)}</strong></span></div>
    {!financing.confirmed&&<small>Bekräfta att lånet tillhör företaget för att ta med kostnadsdelen.</small>}
    {open&&<div className="taxora-expense-panel">
      <strong>Fördelning av låneavin</strong>
      <dl><div><dt>Amortering (minskar skulden)</dt><dd>{money(b.principal)}</dd></div><div><dt>Ränta</dt><dd>{money(b.interest)}</dd></div><div><dt>Avgifter</dt><dd>{money(b.fees)}</dd></div><div><dt>Avrundning</dt><dd>{money(b.rounding)}</dd></div><div><dt>Totalt</dt><dd>{money(b.total)}</dd></div></dl>
      <a href={'/api/accounting-documents/'+encodeURIComponent(doc.id)+'/original'} target="_blank" rel="noreferrer">Visa original</a>
      {financing.confirmed?<small role="status">Bekräftad fördelning · ej bokförd eller avstämd mot betalning.</small>:<>
        <label className="taxora-expense-confirm"><input type="checkbox" checked={checked} disabled={busy||pending} onChange={e=>setChecked(e.target.checked)}/>Jag har kontrollerat originalet. Lånet och samtliga avgifter tillhör företaget, beloppen stämmer och det finns ingen moms att dra av.</label>
        <button type="button" className="taxora-doc-primary" disabled={!checked||!doc.revision||busy||pending} onClick={()=>void save()}>{pending?'Sparar …':'Bekräfta låneavi'}</button>
        <small>Bekräfta inte om lånet är privat, blandat eller om avgifter eller moms är osäkra. Ingen kontering eller betalning görs här.</small>
      </>}
      {error&&<p role="alert">{error}</p>}
    </div>}
  </div>;
}
