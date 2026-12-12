import {useRef,useState} from 'react';
import {bankApi} from '@/features/bank/bankApi';
import type {BankRow} from '@/features/bank/bankApi';
import {bankLinkInput} from '@/features/bank/bankCostView';
import type {DraftDocument} from './documents-core';
import {documentBankRows} from './documentBankEvidence';
import {formatDocumentAmount} from './costSummary';
import {BankMatchIcon} from '@/shared/ui/BankSourceIcon';
import {bankIdentities,bankIdentity} from '@/shared/ui/bankIdentity';

type Evidence={available:boolean;rows:BankRow[]}|null;
export function DocumentBankEvidence({doc,evidence,category,displayAmount,busy,onChanged}:{doc:DraftDocument;evidence:Evidence;
  category?:string|null;displayAmount?:number|null;busy:boolean;onChanged?:()=>void}){
  const [open,setOpen]=useState<string[]>([]);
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
      const expanded=open.includes(row.id);
      const amount=row.review.businessAmount??-row.amount;
      const showAmount=rows.length>1||displayAmount==null||doc.currency!=='SEK'||Math.round(displayAmount*100)!==Math.round(amount*100);
      const name=bankIdentities[bankIdentity(row.bankSource)].name;
      return <div className="taxora-evidence-row" key={row.id}>
        <button type="button" className="taxora-document-match-toggle" aria-expanded={expanded}
          onClick={()=>setOpen(old=>expanded?old.filter(id=>id!==row.id):[...old,row.id])}>
          <BankMatchIcon bank={row.bankSource} state={state} category={category}
            subtitle={row.bookingDate+' · '+name}/>
          {showAmount&&<span className="taxora-evidence-amount">{formatDocumentAmount(amount,'SEK')}</span>}
          <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" aria-hidden="true" className={expanded?'taxora-evidence-chevron is-open':'taxora-evidence-chevron'}><path d="m6 9 6 6 6-6"/></svg>
        </button>
        {expanded&&<div className="taxora-document-match-details">
          <small>{row.description} · {formatDocumentAmount(-row.amount,'SEK')}{row.review.businessAmount!=null&&row.review.businessAmount!==-row.amount?' · Företagets andel '+formatDocumentAmount(row.review.businessAmount,'SEK'):''}</small>
          {row.documentMatch?.confirmedPaymentDate&&<small>Registrerat betalningsdatum: {row.documentMatch.confirmedPaymentDate}</small>}
          {(state==='linked'||state==='stale')&&row.documentMatch?.linkId&&<button type="button" className="taxora-doc-primary taxora-doc-danger taxora-match-remove" disabled={saving||busy} onClick={()=>void act(row,true)}>Ta bort koppling</button>}
        </div>}
        {state==='suggested'&&(bankLinkInput(row)
          ?<button className="taxora-doc-primary taxora-doc-confirm taxora-match-confirm" type="button" disabled={saving||busy} onClick={()=>void act(row)}>Bekräfta matchning</button>
          :<small>Kontrollera bankbetalningen först.</small>)}
      </div>;
    })}
    {!evidence.available&&<small>Fler möjliga matchningar kunde inte kontrolleras.</small>}
    {error&&<small role="alert">{error}</small>}
  </div>;
}
