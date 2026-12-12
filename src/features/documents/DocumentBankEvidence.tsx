import {useRef,useState} from 'react';
import {bankApi} from '@/features/bank/bankApi';
import type {BankRow} from '@/features/bank/bankApi';
import {bankLinkInput} from '@/features/bank/bankCostView';
import type {DraftDocument} from './documents-core';
import {documentBankRows} from './documentBankEvidence';
import {formatDocumentAmount} from './costSummary';
import {BankMatchIcon} from '@/shared/ui/BankSourceIcon';

type Evidence={available:boolean;rows:BankRow[]}|null;
export function DocumentBankEvidence({doc,evidence,category,busy,onChanged}:{doc:DraftDocument;evidence:Evidence;
  category?:string|null;busy:boolean;onChanged?:()=>void}){
  const [open,setOpen]=useState(false);
  const [saving,setSaving]=useState(false);
  const [error,setError]=useState('');
  const pending=useRef(false);
  const rows=documentBankRows(evidence?.rows??[],doc);
  const act=async(row:BankRow,remove=false)=>{
    if(busy||pending.current)return;
    const link=bankLinkInput(row);
    const linkId=row.documentMatch?.linkId;
    if(remove?!linkId:!link)return;
    pending.current=true;setSaving(true);setError('');
    try{
      if(remove)await bankApi.releaseLink(linkId!);
      else if(link!.paymentId)await bankApi.attachPayment(link!);
      else await bankApi.confirmLinks(row.bookingDate.slice(0,7),[link!]);
      onChanged?.();
    }catch(e){setError(e instanceof Error?e.message:'Bankkopplingen kunde inte sparas.');onChanged?.();}
    finally{pending.current=false;setSaving(false);}
  };
  if(!evidence)return <small className="taxora-document-match-note">Kontrollerar bankkoppling…</small>;
  if(!rows.length)return <div className="taxora-document-match-note">{evidence.available?<BankMatchIcon state="unlinked" category={category}/>: 'Bankmatchning kunde inte kontrolleras'}</div>;
  return <div className="taxora-document-evidence">
    {rows.map(row=>{
      const state=row.documentMatch!.state as 'linked'|'suggested'|'stale';
      return <button key={row.id} type="button" className="taxora-document-match-toggle" aria-expanded={open} onClick={()=>setOpen(v=>!v)}>
        <BankMatchIcon bank={row.bankSource} state={state} category={category}/>
        <span>{formatDocumentAmount(-row.amount,'SEK')}</span>
      </button>;
    })}
    {open&&<div className="taxora-document-match-details">
      {rows.map(row=><div key={row.id}>
        <small>{row.bookingDate} · {row.description} · {formatDocumentAmount(-row.amount,'SEK')}</small>
        {row.documentMatch?.state==='suggested'&&(bankLinkInput(row)
          ?<button className="taxora-doc-primary taxora-doc-confirm" type="button" disabled={saving||busy} onClick={()=>void act(row)}>Bekräfta matchning</button>
          :<small>Kontrollera bankbetalningen i Dina företagskostnader först.</small>)}
        {(row.documentMatch?.state==='linked'||row.documentMatch?.state==='stale')&&row.documentMatch.linkId&&
          <button type="button" className="taxora-doc-link" disabled={saving||busy} onClick={()=>void act(row,true)}>Ta bort koppling</button>}
      </div>)}
      {!evidence.available&&<small>Fler möjliga matchningar kunde inte kontrolleras.</small>}
      {error&&<small role="alert">{error}</small>}
    </div>}
  </div>;
}
