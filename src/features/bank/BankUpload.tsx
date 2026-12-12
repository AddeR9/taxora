import { useState } from 'react';
import { BankSourceIcon } from '@/shared/ui/BankSourceIcon';
import { bankFromWorkbookFormat,bankIdentities } from '@/shared/ui/bankIdentity';
import {bankApi,workbookFile} from '@/features/bank/bankApi';
import type {BankAccount,BankInspection,BankBatch} from '@/features/bank/bankApi';

export type PendingBankUpload={id:string;file:File;inspection:BankInspection|null;accounts:BankAccount[]};
export async function inspectBankUpload(file:File):Promise<PendingBankUpload|BankBatch>{
  if(!workbookFile(file)&&file.size>1000000)throw new Error('CSV-filen överstiger 1 MB.');
  const inspection=workbookFile(file)?await bankApi.inspectWorkbook(file):null;
  if(inspection?.accountId)return bankApi.import(inspection.accountId,inspection.periodStart,inspection.periodEnd,file);
  return {id:crypto.randomUUID(),file,inspection,accounts:await bankApi.accounts()};
}
export function BankUpload({item,onComplete,onCancel,disabled}:{item:PendingBankUpload;onComplete:(batch:BankBatch)=>void;onCancel:()=>void;disabled:boolean}){
  const [accounts,setAccounts]=useState(item.accounts);
  const [account,setAccount]=useState('');
  const [kind,setKind]=useState('');
  const [start,setStart]=useState(item.inspection?.periodStart||'');
  const [end,setEnd]=useState(item.inspection?.periodEnd||'');
  const [busy,setBusy]=useState(false);
  const [error,setError]=useState('');
  const eligible=accounts.filter(a=>!item.inspection?.accountSuffix||!a.identified);
  const needsChoice=eligible.length>0;
  const create=!needsChoice||account==='new';
  const save=async()=>{
    setBusy(true);setError('');
    try {
      // Refresh identity before a queued upload is confirmed. Another file may
      // already have established it; never create a second account unnecessarily.
      const current=workbookFile(item.file)?await bankApi.inspectWorkbook(item.file):null;
      if(current?.accountId){onComplete(await bankApi.import(current.accountId,current.periodStart,current.periodEnd,item.file));return;}
      onComplete(await bankApi.import(create?'':account,start,end,item.file,create?kind:undefined));
    }catch(e){setError(e instanceof Error?e.message:'Kontoutdraget kunde inte sparas.');try{setAccounts(await bankApi.accounts());}catch{/* preserve current options */}}
    finally{setBusy(false);}
  };
  return <form className="taxora-bank-inline" onSubmit={e=>{e.preventDefault();void save();}}>
    <h3>{item.inspection?'Kontoutdrag identifierat':'Kontoutdrag – komplettera'}</h3>
    <strong className="taxora-bank-source-label"><BankSourceIcon bank={bankFromWorkbookFormat(item.inspection?.format)} size={30}/>{item.inspection?bankIdentities[bankFromWorkbookFormat(item.inspection.format)].name+(item.inspection.accountSuffix?' · •••• '+item.inspection.accountSuffix:''):item.file.name}</strong>
    {item.inspection?<small>{start} – {end} · {item.inspection.rowCount} transaktioner</small>:<p>CSV-filen saknar konto och uppgift om hela utdragsperioden. Bekräfta dessa uppgifter.</p>}
    {needsChoice&&<label>Vilket konto gäller utdraget?<select required value={account} onChange={e=>setAccount(e.target.value)} disabled={busy||disabled}><option value="">Välj konto</option>{eligible.map(a=><option key={a.id} value={a.id}>{a.label}</option>)}<option value="new">Ett nytt konto</option></select></label>}
    {create&&<fieldset><legend>Vilken typ av konto är detta?</legend>{[['business','Företagskonto'],['private','Privat konto'],['mixed','Både företag och privat']].map(([value,label])=><label key={value} className="taxora-bank-check"><input type="radio" name={'kind-'+item.id} required checked={kind===value} onChange={()=>setKind(value)} disabled={busy||disabled}/>{label}</label>)}</fieldset>}
    {!item.inspection&&<div className="taxora-bank-dates"><label>Period från<input type="date" required value={start} onChange={e=>setStart(e.target.value)} disabled={busy||disabled}/></label><label>Period till<input type="date" required value={end} onChange={e=>setEnd(e.target.value)} disabled={busy||disabled}/></label></div>}
    {error&&<p role="alert">{error}</p>}
    <div className="taxora-bank-choices"><button className="taxora-doc-primary" disabled={busy||disabled||(!create&&!account)||(create&&!kind)||!start||!end}>{busy?'Sparar …':'Bekräfta och spara'}</button><button type="button" className="taxora-bank-secondary" disabled={busy||disabled} onClick={onCancel}>Avbryt</button></div>
    <small>Filen sparas när uppgifterna har bekräftats. Du behöver inte välja filen igen.</small>
  </form>;
}
