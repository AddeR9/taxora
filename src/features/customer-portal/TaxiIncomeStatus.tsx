import {useEffect,useState} from 'react';
import {TaxoraIcon} from '@/shared/ui/TaxoraIcon';
import {portalRequest} from './portalRequest';
import './expense-decision-summary.css';

const states = {
  source_review:'Underlaget behöver ses över',
  overlap_review:'Möjlig överlappning',
  payment_pending:'Betalning ej fastställd',
  provider_evidence_missing:'Avräkningsuppgifter saknas',
  journal_history:'Journalhistorik finns',
  reversal_history:'Motbokningshistorik finns',
  replacement_history:'Rättelsehistorik finns',
  legacy_review:'Tidigare hantering behöver ses över'
} as const;
const providers = {akarnet:'Åkarnet',cabman:'Cabman',uber:'Uber',bolt:'Bolt',unknown:'Intäktsunderlag'} as const;
type Item = {reportId:string;provider:keyof typeof providers;state:keyof typeof states;reportedGross:number|null};
type Overview = {items:Item[];possibleOverlap:boolean};

function parse(value:unknown):Overview {
  if(typeof value!=='object'||value===null)throw new Error('Invalid income overview');
  const data=value as Overview;
  if(!Array.isArray(data.items)||typeof data.possibleOverlap!=='boolean'||data.items.length>50||
    data.items.some(i=>!i||typeof i.reportId!=='string'||
      !Object.prototype.hasOwnProperty.call(providers,i.provider)||
      !Object.prototype.hasOwnProperty.call(states,i.state)||
      (i.reportedGross!==null&&(!Number.isFinite(i.reportedGross)||i.reportedGross<0))))
    throw new Error('Invalid income overview');
  return data;
}

export function TaxiIncomeStatus({month,refreshKey}:{month:string;refreshKey:string}){
  const [snapshot,setSnapshot]=useState<{key:string;data:Overview|null;failed?:boolean}|null>(null);
  const key=month+'|'+refreshKey;
  useEffect(()=>{
    const controller=new AbortController();
    void portalRequest(async signal=>{
      const response=await fetch('/api/accounting/taxi-income-overview?month='+encodeURIComponent(month+'-01'),
        {credentials:'include',cache:'no-store',signal});
      if(response.status===404)return null;
      if(!response.ok||!response.headers.get('content-type')?.includes('application/json'))throw new Error('Income status unavailable');
      return parse(await response.json());
    },controller.signal).then(data=>{
      if(!controller.signal.aborted)setSnapshot({key,data});
    }).catch(()=>{
      if(!controller.signal.aborted)setSnapshot({key,data:null,failed:true});
    });
    return ()=>controller.abort();
  },[key,month]);
  if(snapshot?.key!==key)return null;
  if(snapshot.failed)return <small className="taxora-decision-note" role="status">Intäktsstatus kunde inte hämtas.</small>;
  const data=snapshot.data;
  if(!data?.items.length)return null;
  return <section className="taxora-decision-summary" aria-label="Intäkternas bokföringsstatus">
    <div className="taxora-decision-heading"><TaxoraIcon name="book"/><strong>Intäktsstatus</strong></div>
    <div className="taxora-decision-counts">
      {data.items.map((item,index)=><div key={item.reportId+'-'+index} className="taxora-decision-row is-neutral">
        <strong>{providers[item.provider]}</strong><span>{states[item.state]}</span>
      </div>)}
    </div>
    {data.possibleOverlap&&<small>Intäkterna summeras inte innan eventuell överlappning är utredd.</small>}
    <small className="taxora-decision-note">{data.items.some(i=>i.state==='journal_history'||i.state==='reversal_history'||i.state==='replacement_history')
      ?'Registrerade verifikationer bevaras i journalen. Rättelser kräver spårbar historik.'
      :'Preliminär bedömning. Ändra eller ta bort underlag via befintliga åtgärder.'}</small>
  </section>;
}
