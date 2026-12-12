import { useEffect, useRef, useState } from 'react';
import { getDocumentPaymentDetails, saveDocumentPayment, undoDocumentPayment } from '@/features/documents/accountingDocumentsApi';
import type { DocumentPaymentDetails } from '@/features/documents/accountingDocumentsApi';
import { formatDocumentAmount, formatDocumentDate } from '@/features/documents/costSummary';

// Lazy disclosure behind the existing three-dot menu. Writes are available
// only when the server explicitly enables this isolated pilot and source.
export function PaymentDetailsPanel({id,revision,onClose,refresh,onChanged}:{id:string;revision:string;onClose:()=>void;refresh?:number;onChanged?:()=>void}) {
  const [details,setDetails]=useState<DocumentPaymentDetails|null>(null);
  const [failed,setFailed]=useState(false);
  const [editing,setEditing]=useState(false);
  const [date,setDate]=useState('');
  const [message,setMessage]=useState('');
  const [busy,setBusy]=useState(false);
  const [attempt,setAttempt]=useState(0);
  const pending=useRef(false);
  useEffect(()=>{
    const controller=new AbortController();
    getDocumentPaymentDetails(id,revision,controller.signal).then(result=>{
      if(!controller.signal.aborted) {
        if(result.revision!==revision) setFailed(true);
        else {setDetails(result);setDate(result.paymentDate??'');}
      }
    }).catch(()=>{if(!controller.signal.aborted)setFailed(true);});
    return ()=>controller.abort();
  },[id,revision,attempt,refresh]);

  const hasDetails=details && (details.kind==='recorded'||details.kind==='suggested') &&
    !!details.paymentDate && typeof details.amount==='number' && Number.isFinite(details.amount);
  const canWrite=!!details && !failed && (details.canRegister===true||!!details.editableAllocationId) &&
    typeof details.grossAmount==='number' && Number.isFinite(details.grossAmount) && details.grossAmount>0 &&
    !!details.earliestPaymentDate && !!details.latestPaymentDate;
  const validDate=canWrite && !!date && date>=details!.earliestPaymentDate! && date<=details!.latestPaymentDate!;

  const reload=()=>{
    setDetails(null);setFailed(false);setEditing(false);setAttempt(n=>n+1);
  };
  const submit=async(undo=false)=>{
    if(!canWrite || !details || pending.current || (undo ? !details.editableAllocationId : !validDate))return;
    pending.current=true;setBusy(true);setMessage('');
    try {
      if(undo) await undoDocumentPayment(id,revision,details.editableAllocationId!);
      else await saveDocumentPayment(id,{revision,paymentDate:date,amount:details.grossAmount!,replaceAllocationId:details.editableAllocationId,expectedBankLinkId:details.expectedBankLinkId});
      setMessage(undo?'Betalningen är återställd.':'Betalningen är sparad.');
      onChanged?.();
    }catch{
      setMessage('Kunde inte bekräfta ändringen. Kontrollera uppgifterna igen.');
    }finally{
      reload();pending.current=false;setBusy(false);
    }
  };

  return <section className="taxora-doc-edit" aria-label="Betalningsuppgifter">
    <strong>Betalningsuppgifter</strong>
    <div aria-live="polite">
      {failed?'Kunde inte hämta uppgifterna.':!details?'Hämtar uppgifter…':hasDetails?
        <><div>{details.kind==='suggested'?'Föreslaget betalningsdatum':'Registrerat betalningsdatum'}: {formatDocumentDate(details.paymentDate)}</div>
          <div>{details.kind==='suggested'?'Föreslaget belopp':'Registrerat belopp'}: {formatDocumentAmount(details.amount!,'SEK')}</div></>:
        canWrite?'': 'Inga betalningsuppgifter att visa.'}
      {details?.expectedBankLinkId&&<div>Bankunderlaget är redan kopplat. Bekräfta att betalningsdatumet stämmer.</div>}
      {message&&<div>{message}</div>}
    </div>
    {canWrite && (details!.canRegister || editing) && <div className="taxora-payment-fields">
      <label>När betalades den?<input type="date" value={date} min={details!.earliestPaymentDate!}
        max={details!.latestPaymentDate!} disabled={busy||!!details!.expectedBankLinkId} onChange={e=>setDate(e.target.value)}/></label>
      <span>{formatDocumentAmount(details!.grossAmount!,'SEK')}</span>
      <button type="button" className="taxora-doc-primary taxora-doc-confirm" disabled={busy||!validDate}
        onClick={()=>void submit()}>{details!.editableAllocationId?'Spara betalning':'Bekräfta betalning'}</button>
      {editing&&<button type="button" className="taxora-doc-link" disabled={busy} onClick={()=>{setEditing(false);setDate(details!.paymentDate??'');}}>Avbryt</button>}
    </div>}
    {canWrite && details!.editableAllocationId && !editing && <div className="taxora-payment-actions">
      <button type="button" className="taxora-doc-link" disabled={busy} onClick={()=>setEditing(true)}>Ändra betalning</button>
      <button type="button" className="taxora-doc-link" disabled={busy} onClick={()=>void submit(true)}>Ångra betalning</button>
    </div>}
    <button type="button" className="taxora-doc-link" disabled={busy} onClick={onClose}>Stäng</button>
  </section>;
}
