import { useEffect, useRef, useState } from 'react';
import { PeriodDocuments } from '@/features/agency-portal/AgencyDocuments';
import { agencyApi } from '@/features/agency-portal/agencyApi';
import type { ReviewQueueRow } from '@/features/agency-portal/agencyApi';
import type { QueueFilters } from '@/features/agency-portal/AgencyReviewQueue';
import { agencyMonthLabel } from '@/features/agency-portal/AgencyMonthlyRegister';

export function AgencyQueueReviewSession({initialRow,initialTotal,filters,onExit,onBusy,onChanged}:{
  initialRow:ReviewQueueRow;initialTotal:number;filters:QueueFilters;onExit:()=>void;onBusy:(busy:boolean)=>void;onChanged:()=>void;
}){
  const [current,setCurrent]=useState<ReviewQueueRow|null>(initialRow);
  const [approved,setApproved]=useState(0);
  const [skipped,setSkipped]=useState(0);
  const [reviewBusy,setReviewBusy]=useState(false);
  const [advancing,setAdvancing]=useState(false);
  const [finished,setFinished]=useState(false);
  const [error,setError]=useState('');
  const [remaining,setRemaining]=useState<number|null>(initialTotal);
  const handled=useRef(new Set<string>());
  const locked=useRef(false);
  const live=useRef(true);
  useEffect(()=>{live.current=true;return()=>{live.current=false;};},[]);
  useEffect(()=>{onBusy(reviewBusy||advancing);return()=>onBusy(false);},[reviewBusy,advancing,onBusy]);
  const next=async()=>{
    if(locked.current)return;
    locked.current=true;setAdvancing(true);setError('');setCurrent(null);
    try{
      // Restart from the oldest remaining row because an approval removes a row from the queue.
      // Keep locally skipped IDs out of this session without changing their server status.
      for(let page=0;page<=10000;page++){
        const data=await agencyApi.reviewQueue(filters.month,filters.kind,filters.search,page);
        if(!live.current)return;
        setRemaining(data.total);
        const row=data.rows.find(r=>!handled.current.has(r.id));
        if(row){setCurrent(row);return;}
        if(!data.rows.length||(page+1)*25>=data.total){setFinished(true);return;}
      }
      setError('Urvalet är för stort. Återgå till kön och välj ett mindre urval.');
    }catch(e){if(live.current)setError(e instanceof Error?e.message:'Nästa underlag kunde inte hämtas.');}
    finally{locked.current=false;if(live.current)setAdvancing(false);}
  };
  const handle=(action:'approve'|'skip')=>{
    if(!current||locked.current||handled.current.has(current.id))return;
    handled.current.add(current.id);
    if(action==='approve'){setApproved(n=>n+1);onChanged();}
    else setSkipped(n=>n+1);
    void next();
  };
  const done=approved+skipped;
  return <section className="agency-portal-panel agency-workspace-panel agency-review-session" aria-label="Granskningsomgång">
    <div className="agency-review-progress">
      <div><strong>Granskningsomgång</strong><small>{approved} granskade · {skipped} överhoppade · {initialTotal} i urvalet vid start</small></div>
      <div><strong>{done} hanterade</strong>{remaining!==null&&<small>{remaining} kvar i aktuellt serverurval (inkl. överhoppade)</small>}</div>
      <progress aria-label="Hanterade underlag av ursprungligt urval" value={Math.min(done,Math.max(1,initialTotal))} max={Math.max(1,initialTotal)}/>
    </div>
    {approved>0&&<p className="portal-feedback" role="status">{approved} underlag granskade i denna omgång. Ingen bokföring har skett.</p>}
    {advancing&&<p role="status">Hämtar nästa underlag …</p>}
    {error&&<div className="portal-feedback portal-feedback-error" role="alert">{error} <button type="button" className="portal-minor-action" onClick={()=>void next()} disabled={advancing}>Hämta nästa igen</button></div>}
    {finished&&<div className="agency-review-finished"><h2>Granskningsomgången är klar</h2><p>{approved} godkända granskningar och {skipped} överhoppade underlag. Överhoppade underlag ligger kvar i kön.</p><button type="button" className="agency-primary" onClick={onExit}>Tillbaka till granskningskön</button></div>}
    {current&&!advancing&&<><div className="agency-review-customer"><strong>{current.customerName}</strong><small>{current.period?agencyMonthLabel(current.period.slice(0,7)):'Månad saknas'} · {current.fileName}</small></div>
      <PeriodDocuments key={current.organizationId+':'+current.id} organizationId={current.organizationId} month={current.period?.slice(0,7)??'unassigned'} initialDocumentId={current.id} refreshVersion={0} queueMode onBusy={setReviewBusy} onReviewed={()=>handle('approve')} onSkip={()=>handle('skip')}/>
    </>}
  </section>;
}
