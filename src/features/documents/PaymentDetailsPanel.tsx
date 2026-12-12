import { useEffect, useRef, useState } from 'react';
import { getDocumentPaymentDetails, saveDocumentPayment, undoDocumentPayment, requestLockedPaymentCorrection, withdrawLockedPaymentCorrection } from '@/features/documents/accountingDocumentsApi';
import type { DocumentPaymentDetails } from '@/features/documents/accountingDocumentsApi';
import { formatDocumentAmount, formatDocumentDate } from '@/features/documents/costSummary';

// Lazy disclosure behind the existing three-dot menu. Writes are available
// only when the server explicitly enables this isolated pilot and source.
export function PaymentDetailsPanel({id,revision,onClose,refresh,onChanged}:{id:string;revision:string;onClose:()=>void;refresh?:number;onChanged?:()=>void}) {
  const [details,setDetails]=useState<DocumentPaymentDetails|null>(null);
  const [failed,setFailed]=useState(false);
  const [editing,setEditing]=useState(false);
  const [selected,setSelected]=useState<string|null>(null);
  const [lockedEdit,setLockedEdit]=useState(false);
  const [amount,setAmount]=useState('');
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
        else {setDetails(result);setDate(result.paymentDate??'');setAmount(String(result.remainingAmount??result.grossAmount??''));}
      }
    }).catch(()=>{if(!controller.signal.aborted)setFailed(true);});
    return ()=>controller.abort();
  },[id,revision,attempt,refresh]);

  const selectedPayment=details?.payments?.find(p=>p.allocationId===selected);
  const activeIds=details?.payments?.map(p=>p.allocationId)??(details?.editableAllocationId?[details.editableAllocationId]:[]);
  const targetId=selectedPayment?.allocationId??details?.editableAllocationId;
  const hasDetails=details && (details.kind==='recorded'||details.kind==='suggested') &&
    !!details.paymentDate && typeof details.amount==='number' && Number.isFinite(details.amount);
  const canWrite=!!details && !failed && (details.canRegister===true||!!details.editableAllocationId||!!selectedPayment?.canEdit) &&
    typeof details.grossAmount==='number' && Number.isFinite(details.grossAmount) && details.grossAmount>0 &&
    !!details.earliestPaymentDate && !!details.latestPaymentDate;
  const limit=details?.expectedBankLinkId?details.grossAmount!:editing?(selectedPayment?.amount??details?.grossAmount??0)+(details?.remainingAmount??0):details?.remainingAmount??details?.grossAmount??0;
  const numericAmount=Number(amount.replace(',','.'));
  const dayDifference=details?.expectedBankLinkId&&details.paymentDate&&date?Math.abs(Date.parse(date)-Date.parse(details.paymentDate))/86400000:0;
  const validDate=canWrite && !!date && date>=details!.earliestPaymentDate! && date<=details!.latestPaymentDate! && dayDifference<=30;
  const validAmount=Number.isFinite(numericAmount)&&numericAmount>0&&numericAmount<=limit&&Math.abs(numericAmount*100-Math.round(numericAmount*100))<0.000001;

  const reload=()=>{
    setDetails(null);setFailed(false);setEditing(false);setLockedEdit(false);setSelected(null);setAttempt(n=>n+1);
  };
  const submit=async(undo=false, item?:NonNullable<DocumentPaymentDetails['payments']>[number])=>{
    const undoId=item?.allocationId??targetId;
    if(!details || failed || pending.current || (undo ? !undoId||!(item?.canEdit??canWrite) : !canWrite||!validDate||!validAmount))return;
    pending.current=true;setBusy(true);setMessage('');
    try {
      if(undo) await undoDocumentPayment(id,revision,undoId!,item?.correctableEventId??selectedPayment?.correctableEventId,item?.correctableProposalId??selectedPayment?.correctableProposalId);
      else await saveDocumentPayment(id,{revision,paymentDate:date,amount:numericAmount,replaceAllocationId:editing?targetId:null,expectedBankLinkId:details.expectedBankLinkId,expectedActiveAllocationIds:activeIds,expectedEventId:selectedPayment?.correctableEventId,expectedProposalId:selectedPayment?.correctableProposalId});
      setMessage(undo?'Betalningen är återställd.':'Betalningen är sparad.');
      onChanged?.();
    }catch{
      setMessage('Kunde inte bekräfta ändringen. Kontrollera uppgifterna igen.');
    }finally{
      reload();pending.current=false;setBusy(false);
    }
  };

  const requestCorrection=async(item:NonNullable<DocumentPaymentDetails['payments']>[number],undo:boolean)=>{
    if(!details||failed||pending.current||!item.lockedEventId||item.correctionRequested||
      (!undo&&(!date||!details.earliestPaymentDate||!details.latestPaymentDate||
       date<details.earliestPaymentDate||date>details.latestPaymentDate||!Number.isFinite(numericAmount)||numericAmount<=0||
       numericAmount>item.amount+(details.remainingAmount??0))))return;
    pending.current=true;setBusy(true);setMessage('');
    try {
      await requestLockedPaymentCorrection(id,{revision,allocationId:item.allocationId,eventId:item.lockedEventId,
        ...(!undo?{replacementPaymentDate:date,replacementAmount:numericAmount}:{})});
      setMessage('Rättelse begärd. Den låsta perioden är oförändrad.');onChanged?.();
    }catch{setMessage('Kunde inte spara rättelsebegäran. Kontrollera uppgifterna igen.');}
    finally{reload();pending.current=false;setBusy(false);}
  };
  const withdrawCorrection=async(item:NonNullable<DocumentPaymentDetails['payments']>[number])=>{
    if(!details||failed||pending.current||!item.lockedEventId||!item.pendingCorrection)return;
    pending.current=true;setBusy(true);setMessage('');
    try {
      await withdrawLockedPaymentCorrection(id,{revision,eventId:item.lockedEventId,requestId:item.pendingCorrection.requestId});
      setMessage('Rättelsebegäran är återkallad. Betalningen är oförändrad.');onChanged?.();
    }catch{setMessage('Kunde inte återkalla begäran. Kontrollera uppgifterna igen.');}
    finally{reload();pending.current=false;setBusy(false);}
  };
  return <section className="taxora-doc-edit" aria-label="Betalningsuppgifter">
    <strong>Betalningsuppgifter</strong>
    <div aria-live="polite">
      {failed?'Kunde inte hämta uppgifterna.':!details?'Hämtar uppgifter…':hasDetails?
        <><div>{details.kind==='suggested'?'Föreslaget betalningsdatum':'Registrerat betalningsdatum'}: {formatDocumentDate(details.paymentDate)}</div>
          <div>{details.kind==='suggested'?'Föreslaget belopp':'Registrerat belopp'}: {formatDocumentAmount(details.amount!,'SEK')}</div></>:
        details.kind==='recorded'&&typeof details.amount==='number'?<div>Registrerat belopp: {formatDocumentAmount(details.amount,'SEK')}</div>:canWrite?'': 'Inga betalningsuppgifter att visa.'}
      {details?.expectedBankLinkId&&<div>Bankunderlaget är redan kopplat. Bankens bokföringsdatum: {formatDocumentDate(details.paymentDate)}. Bekräfta faktiskt betalningsdatum (högst 30 dagars skillnad; kontrollera originalet).</div>}
      {message&&<div>{message}</div>}
    </div>
    {details?.remainingAmount!=null&&<div>Återstår att registrera: {formatDocumentAmount(details.remainingAmount,'SEK')}</div>}
    {details?.payments?.map(p=><div key={p.allocationId} className="taxora-payment-actions"><span>{formatDocumentDate(p.paymentDate)} · {formatDocumentAmount(p.amount,'SEK')}</span>{p.requiresLockedPeriodCorrection&&<small>{p.correctionRequested?'Rättelse begärd – ännu inte genomförd.':'Perioden är låst – rättelsen måste ske separat.'}</small>}{p.pendingCorrection&&<><small>{p.pendingCorrection.replacementAmount!=null?'Begärt belopp '+formatDocumentAmount(p.pendingCorrection.replacementAmount,'SEK')+' · '+formatDocumentDate(p.pendingCorrection.replacementPaymentDate):'Begärt att återkalla betalningen.'}</small><button type="button" className="taxora-doc-link" disabled={busy||failed||editing||lockedEdit} onClick={()=>void withdrawCorrection(p)}>Återkalla begäran</button></>}{p.lockedEventId&&!p.correctionRequested&&!editing&&!lockedEdit&&<><button type="button" className="taxora-doc-link" disabled={busy||failed} onClick={()=>{setSelected(p.allocationId);setDate(p.paymentDate);setAmount(String(p.amount));setLockedEdit(true);}}>Begär rättelse</button><button type="button" className="taxora-doc-link" disabled={busy||failed} onClick={()=>void requestCorrection(p,true)}>Begär återkallelse</button></>}{p.correctableProposalId&&<small>Ändring eller ångring återkallar även konteringsförslaget.</small>}{p.canEdit&&!editing&&!lockedEdit&&<><button type="button" className="taxora-doc-link" disabled={busy} onClick={()=>{setSelected(p.allocationId);setDate(p.paymentDate);setAmount(String(p.amount));setEditing(true);}}>Ändra</button><button type="button" className="taxora-doc-link" disabled={busy} onClick={()=>void submit(true,p)}>Ångra</button></>}</div>)}
    {lockedEdit&&selectedPayment&&<div className="taxora-payment-fields">
      <small>Ändringen sparas som en begäran. Inget bokförs eller ändras i den låsta perioden.</small>
      <label>Korrekt betalningsdatum<input type="date" value={date} min={details?.earliestPaymentDate??undefined} max={details?.latestPaymentDate??undefined} disabled={busy} onChange={e=>setDate(e.target.value)}/></label>
      <label>Korrekt belopp (kr)<input inputMode="decimal" value={amount} disabled={busy} onChange={e=>setAmount(e.target.value)}/></label>
      <button type="button" className="taxora-doc-primary" disabled={busy||failed} onClick={()=>void requestCorrection(selectedPayment,false)}>Spara rättelsebegäran</button>
      <button type="button" className="taxora-doc-link" disabled={busy} onClick={()=>{setLockedEdit(false);setSelected(null);}}>Avbryt</button>
    </div>}
    {!lockedEdit&&canWrite && (details!.canRegister || editing) && <div className="taxora-payment-fields">
      <label>När betalades den?<input type="date" value={date} min={details!.earliestPaymentDate!}
        max={details!.latestPaymentDate!} disabled={busy} onChange={e=>setDate(e.target.value)}/></label>
      {details!.expectedBankLinkId?<span>{formatDocumentAmount(details!.grossAmount!,'SEK')}</span>:<label>Betalt belopp (kr)<input inputMode="decimal" value={amount} disabled={busy} onChange={e=>setAmount(e.target.value)}/></label>}
      <button type="button" className="taxora-doc-primary taxora-doc-confirm" disabled={busy||!validDate||!validAmount}
        onClick={()=>void submit()}>{editing?'Spara betalning':'Bekräfta betalning'}</button>
      {editing&&<button type="button" className="taxora-doc-link" disabled={busy} onClick={()=>{setEditing(false);setSelected(null);setDate(details!.paymentDate??'');setAmount(String(details!.remainingAmount??details!.grossAmount??''));}}>Avbryt</button>}
    </div>}
    {canWrite && details!.editableAllocationId && !editing && <div className="taxora-payment-actions">
      <button type="button" className="taxora-doc-link" disabled={busy} onClick={()=>{setAmount(String(details!.amount??details!.grossAmount??''));setEditing(true);}}>Ändra betalning</button>
      <button type="button" className="taxora-doc-link" disabled={busy} onClick={()=>void submit(true)}>Ångra betalning</button>
    </div>}
    <button type="button" className="taxora-doc-link" disabled={busy} onClick={onClose}>Stäng</button>
  </section>;
}
