import { useEffect, useState } from 'react';
import { getDocumentPaymentDetails } from './accountingDocumentsApi';
import type { DocumentPaymentDetails } from './accountingDocumentsApi';
import { formatDocumentAmount, formatDocumentDate } from './costSummary';

// Lazy read-only disclosure behind the existing three-dot menu.
export function PaymentDetailsPanel({id,revision,onClose}:{id:string;revision:string;onClose:()=>void}) {
  const [details,setDetails]=useState<DocumentPaymentDetails|null>(null);
  const [failed,setFailed]=useState(false);
  useEffect(()=>{
    const controller=new AbortController();
    getDocumentPaymentDetails(id,revision,controller.signal).then(result=>{
      if(!controller.signal.aborted) {
        if(result.revision!==revision) setFailed(true);
        else setDetails(result);
      }
    }).catch(()=>{if(!controller.signal.aborted)setFailed(true);});
    return ()=>controller.abort();
  },[id,revision]);
  const hasDetails=details && (details.kind==='recorded'||details.kind==='suggested') &&
    !!details.paymentDate && typeof details.amount==='number' && Number.isFinite(details.amount);
  return <section className="taxora-doc-edit" aria-label="Betalningsuppgifter">
    <strong>Betalningsuppgifter</strong>
    <div aria-live="polite">
      {failed?'Kunde inte hämta uppgifterna.':!details?'Hämtar uppgifter…':hasDetails?
        <><div>{details.kind==='suggested'?'Föreslaget betalningsdatum':'Registrerat betalningsdatum'}: {formatDocumentDate(details.paymentDate)}</div>
          <div>{details.kind==='suggested'?'Föreslaget belopp':'Registrerat belopp'}: {formatDocumentAmount(details.amount!,'SEK')}</div></>:
        'Inga betalningsuppgifter att visa.'}
    </div>
    <button type="button" className="taxora-doc-link" onClick={onClose}>Stäng</button>
  </section>;
}
