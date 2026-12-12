import { useEffect, useRef, useState } from 'react';
import { getMonthlyPaymentProposals, confirmMonthlyPaymentProposals } from '@/features/documents/accountingDocumentsApi';
import type { MonthlyPaymentProposal } from '@/features/documents/accountingDocumentsApi';
import type { DraftDocument } from '@/features/documents/AccountingDocuments';
import { formatDocumentAmount, formatDocumentDate } from '@/features/documents/costSummary';

// Only available in the server-enabled pilot. Never treats the cost total as
// the payment total, never asks the user to confirm missing payment evidence.
export function MonthlyPaymentConfirmation({month,documents,refresh,busy,onChanged}:{
  month:string;documents:DraftDocument[];refresh:number;busy:boolean;onChanged:()=>void
}) {
  const [items,setItems]=useState<MonthlyPaymentProposal[]>([]);
  const [open,setOpen]=useState(false);
  const [selected,setSelected]=useState<string[]>([]);
  const [saving,setSaving]=useState(false);
  const [message,setMessage]=useState('');
  const [attempt,setAttempt]=useState(0);
  const pending=useRef(false);
  useEffect(()=>{
    const controller=new AbortController();
    setItems([]);setSelected([]);setOpen(false);
    getMonthlyPaymentProposals(month,controller.signal).then(result=>{
      if(!controller.signal.aborted&&result.available) setItems(result.items);
    }).catch(()=>{/* Optional pilot; existing document flow remains available. */});
    return ()=>controller.abort();
  },[month,documents,refresh,attempt]);

  const choices=items.filter(i=>selected.includes(i.documentId));
  const confirm=async()=>{
    if(busy||pending.current||!choices.length)return;
    pending.current=true;setSaving(true);setMessage('');
    try{
      const result=await confirmMonthlyPaymentProposals(month,choices);
      setMessage(result.count===1?'1 betalning sparad.':result.count+' betalningar sparade.');
      onChanged();
    }catch{setMessage('Förslagen har ändrats. Kontrollera listan igen.');}
    finally{setItems([]);setSelected([]);setOpen(false);setAttempt(n=>n+1);pending.current=false;setSaving(false);}
  };
  if(!items.length&&!message)return null;
  return <section className="taxora-doc-edit taxora-monthly-payments" aria-label="Betalningsförslag">
    {message&&<div role="status">{message}</div>}
    {!!items.length&&!open&&<button type="button" className="taxora-doc-link" disabled={busy||saving}
      onClick={()=>{setOpen(true);setSelected(items.map(i=>i.documentId));setMessage('');}}>Visa betalningsförslag ({items.length})</button>}
    {open&&!!items.length&&<>
      <strong>Betalningsförslag</strong>
      {items.map(item=><label key={item.documentId} className="taxora-monthly-payment-row">
        <input type="checkbox" checked={selected.includes(item.documentId)} disabled={busy||saving}
          onChange={e=>setSelected(old=>e.target.checked?[...old,item.documentId]:old.filter(id=>id!==item.documentId))}/>
        <span><strong>{item.name}</strong><small>{formatDocumentDate(item.paymentDate)}</small></span>
        <strong>{formatDocumentAmount(item.amount,'SEK')}</strong>
      </label>)}
      <div className="taxora-monthly-payment-total">Valt belopp <strong>{formatDocumentAmount(choices.reduce((sum,i)=>sum+i.amount,0),'SEK')}</strong></div>
      <button type="button" className="taxora-doc-primary taxora-doc-confirm" disabled={busy||saving||!choices.length}
        onClick={()=>void confirm()}>Bekräfta betalningar ({choices.length})</button>
      <button type="button" className="taxora-doc-link" disabled={saving} onClick={()=>setOpen(false)}>Stäng</button>
    </>}
  </section>;
}
