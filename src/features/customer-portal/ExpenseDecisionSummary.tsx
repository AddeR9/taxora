import {useEffect,useMemo,useState} from 'react';
import {TaxoraIcon} from '@/shared/ui/TaxoraIcon';
import type {DraftDocument} from '@/features/documents/documents-core';
import {portalRequest} from './portalRequest';
import {readExpenseDecisions} from './expenseDecisionApi';
import {DecisionState,selectDecisionDocuments,summarizeDecisions} from './expenseDecisionView';
import type {DecisionOverview} from './expenseDecisionView';
import './expense-decision-summary.css';

export function ExpenseDecisionSummary({month,documents,refresh}:{month:string;documents:DraftDocument[];refresh:number}){
  const selection=useMemo(()=>selectDecisionDocuments(documents,month),[documents,month]);
  const [snapshot,setSnapshot]=useState<{selection:typeof selection;refresh:number;data:DecisionOverview|null}|null>(null);
  const [failed,setFailed]=useState<{selection:typeof selection;refresh:number}|null>(null);
  useEffect(()=>{
    if(!selection.length)return;
    const controller=new AbortController();
    void portalRequest(signal=>readExpenseDecisions(selection,signal),controller.signal)
      .then(data=>{if(!controller.signal.aborted){setSnapshot({selection,refresh,data});setFailed(null);}})
      .catch(()=>{if(!controller.signal.aborted){setSnapshot(null);setFailed({selection,refresh});}});
    return ()=>controller.abort();
  },[selection,refresh]);
  if(!selection.length)return null;
  // Optional data never blocks existing expense controls. A stale snapshot
  // is hidden synchronously, before the next effect starts.
  if(failed?.selection===selection&&failed.refresh===refresh)
    return <p className="taxora-decision-note" role="status">Bokföringsstatus kunde inte hämtas.</p>;
  const data=snapshot?.selection===selection&&snapshot.refresh===refresh?snapshot.data:null;
  if(!data)return null;
  const count=summarizeDecisions(data);
  const needsReview=new Set(data.items.filter(i=>i.state===DecisionState.DocumentReview).map(i=>i.documentId));
  const names=selection.filter(d=>needsReview.has(d.id));
  const rows=[
    {label:'Bokförda',value:count.booked,kind:'booked'},
    {label:'Motbokade',value:count.reversed,kind:'neutral'},
    {label:'Förhandskontering klar',value:count.preview,kind:'neutral'},
    {label:'Bearbetas',value:count.processing,kind:'neutral'},
    {label:'Betalning ej fastställd',value:count.waiting,kind:'neutral'},
    {label:'Behöver ses över',value:count.review,kind:'review'},
    {label:'Ej bokföringsklara',value:count.system,kind:'neutral'}
  ];
  return <section className="taxora-decision-summary" aria-label="Bokföringsstatus för underlag">
    <div className="taxora-decision-heading"><TaxoraIcon name="book"/><strong>Bokföringsstatus</strong>
      <span>{selection.length} underlag</span></div>
    <div className="taxora-decision-counts">
      {rows.filter(r=>r.value>0).map(r=><div key={r.kind+r.label} className={'taxora-decision-row is-'+r.kind}>
        <span>{r.label}</span><strong>{r.value}</strong>
      </div>)}
    </div>
    {!!names.length&&<div className="taxora-decision-review">
      {names.slice(0,3).map(d=><div key={d.id}><TaxoraIcon name="document" size={16}/><span>{d.name}</span></div>)}
      {names.length>3&&<small>+ {names.length-3} underlag</small>}
      <small>Se underlagen nedan.</small>
    </div>}
    <small className="taxora-decision-note">Avser månadens kvitton och fakturor, inte hela bokföringsperioden.</small>
  </section>;
}
