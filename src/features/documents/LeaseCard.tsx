import { DocumentReviewAction } from '@/features/documents/DocumentReviewAction';
import { useState } from 'react';
import type { DraftDocument } from '@/features/documents/AccountingDocuments';
import type { LeaseView } from '@/features/documents/accountingDocumentsApi';
import { formatDocumentAmount } from '@/features/documents/costSummary';
const labels:Record<string,string>={lease_periodic:'Löpande leasingavgift',lease_initial:'Förhöjd eller förutbetald leasingavgift',lease_deposit:'Deposition',lease_buyout:'Utköp',lease_other:'Övrig leasingpost',fee:'Avgift',rounding:'Avrundning'};
export function LeaseCard({doc,busy,onConfirm}:{doc:DraftDocument;busy:boolean;onConfirm:(id:string,revision:string)=>Promise<{revision:string;lease:LeaseView}>}){
  const [open,setOpen]=useState(false),[checked,setChecked]=useState(false),[pending,setPending]=useState(false),[error,setError]=useState('');
  const lease=doc.lease;
  if(!lease)return null;
  const periodic=lease.state==='periodic'&&!!lease.breakdown;
  const money=(n:number|null|undefined)=>n==null?'–':formatDocumentAmount(n,doc.currency);
  async function save(){
    if(!periodic||!checked||!doc.revision||busy||pending)return;
    setPending(true);setError('');
    try{await onConfirm(doc.id,doc.revision);setOpen(false);}
    catch(e){setError(e instanceof Error?e.message:'Bekräftelsen kunde inte sparas.');}
    finally{setPending(false);}
  }
  return <div className="taxora-expense-preview taxora-financing">
    <div className="taxora-allocation-summary taxora-financing-overview">
      <div className="taxora-allocation-summary-info">
        <span className={'taxora-allocation-status'+(lease.confirmed?' is-confirmed':' is-pending')}>{lease.confirmed?'Bekräftad leasingavi':periodic?'Behöver kontrolleras':'Särskild bedömning'}</span>
        <small className="taxora-allocation-summary-hint">{lease.confirmed?'Utgift inkl. moms · ej bokförd':periodic?'Löpande leasingavgift identifierad':'Räknas inte med i utgiftssumman ännu.'}</small>
      </div>
      <DocumentReviewAction open={open} disabled={busy||pending} primary={!lease.confirmed} onToggle={()=>setOpen(!open)} label={lease.confirmed?'Visa leasingavi':'Kontrollera leasingavi'}>
        <div className="taxora-expense-panel">
      <strong>Leasingunderlag</strong>
      <dl>{lease.lines?.map((l,i)=><div key={i}><dt>{l.description||labels[l.nature]||'Okänd rad'}<small> {labels[l.nature]||''}</small></dt><dd>{money(l.amount)}</dd></div>)}
      <div><dt>Totalt</dt><dd>{money(doc.grossAmount)}</dd></div><div><dt>Moms enligt underlaget</dt><dd>{money(doc.vatAmount)}</dd></div></dl>
      <a href={'/api/accounting-documents/'+encodeURIComponent(doc.id)+'/original'} download>Öppna originalunderlag</a>
      {!periodic?<p>Förhöjd avgift, deposition, utköp, blandade eller oklara leasingunderlag behöver särskild kontroll. Taxora räknar inte automatiskt hela beloppet som en kostnad.</p>:lease.confirmed?<small role="status">Bekräftad löpande leasingutgift. Momsavdrag, bokföring och betalning är inte fastställda.</small>:<>
        <label className="taxora-expense-confirm"><input type="checkbox" checked={checked} disabled={busy||pending} onChange={e=>setChecked(e.target.checked)}/>Jag har kontrollerat avtalet och originalet. Detta är en vanlig löpande hyresavgift för företaget, inte förhöjd första avgift, deposition, utköp eller en avbetalning på ett köp.</label>
        <button type="button" className="taxora-doc-primary taxora-doc-confirm" disabled={!checked||!doc.revision||busy||pending} onClick={()=>void save()}>{pending?'Sparar …':'Bekräfta leasingavi'}</button>
        <small>Beloppet visas inklusive moms. Ingen avdragsrätt eller bokföringsmässig klassificering fastställs här.</small>
      </>}
      {error&&<p role="alert">{error}</p>}
        </div>
      </DocumentReviewAction>
    </div>
  </div>;
}
