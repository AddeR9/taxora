import { useEffect, useState } from 'react';
import { agencyApi } from '@/features/agency-portal/agencyApi';
import type { ReviewQueueKind, ReviewQueuePage, ReviewQueueRow } from '@/features/agency-portal/agencyApi';
import { agencyMonths, agencyMonthLabel } from '@/features/agency-portal/AgencyMonthlyRegister';
export type QueueFilters={month:string;kind:ReviewQueueKind;search:string;page:number};
export const defaultQueueFilters:QueueFilters={month:'all',kind:'all',search:'',page:0};
const labels:Record<ReviewQueueKind,string>={all:'Alla dokument',receipt:'Kvitton',invoice:'Fakturor',other:'Övriga underlag',report:'Månadsrapporter'};
const dateFormat=new Intl.DateTimeFormat('sv-SE',{dateStyle:'medium',timeZone:'Europe/Stockholm'});
const periodLabel=(period:string|null)=>period?agencyMonthLabel(period.slice(0,7)):'Månad saknas';
export function AgencyReviewQueue({filters,onFilters,onOpen}:{
  filters:QueueFilters;onFilters:(value:QueueFilters)=>void;onOpen:(row:ReviewQueueRow,total:number)=>void;
}){
  const {month,kind,search,page}=filters;
  const [snapshot,setSnapshot]=useState<{key:string;data:ReviewQueuePage}|null>(null);
  const [revision,setRevision]=useState(0);
  const [loading,setLoading]=useState(true);
  const [error,setError]=useState('');
  const key=JSON.stringify([month,kind,search,page,revision]);
  useEffect(()=>{
    let active=true;
    setLoading(true);setError('');
    const timer=window.setTimeout(()=>{
      agencyApi.reviewQueue(month,kind,search,page).then(data=>{if(active)setSnapshot({key,data});})
        .catch(e=>{if(active)setError(e instanceof Error?e.message:'Kunde inte hämta granskningskön.');})
        .finally(()=>{if(active)setLoading(false);});
    },search?250:0);
    return()=>{active=false;window.clearTimeout(timer);};
  },[key,month,kind,search,page]);
  const data=snapshot?.key===key?snapshot.data:null;
  const update=(patch:Partial<QueueFilters>)=>onFilters({...filters,...patch,page:patch.page??0});
  const currentMonth= new Intl.DateTimeFormat('sv-SE',{year:'numeric',month:'2-digit',timeZone:'Europe/Stockholm'}).format(new Date());
  const months=[...new Set([currentMonth,...agencyMonths()])];
  const stats:ReviewQueueKind[]=['all','receipt','invoice','other','report'];
  return <>
    <p className="portal-muted">Granska underlag för alla anslutna kunder i samma arbetsyta. Äldsta först.</p>
    <div className="agency-queue-stats" aria-label="Typ av granskningsuppgift">
      {stats.map(k=><button key={k} type="button" className="agency-portal-stat agency-workspace-stat" aria-pressed={kind===k} onClick={()=>update({kind:k})}><span>{labels[k]}</span><strong>{data?data.summary[k==='all'?'documents':k]:'–'}</strong></button>)}
    </div>
    <section className="agency-portal-panel agency-workspace-panel" aria-labelledby="review-queue-title">
      <div className="agency-portal-section-heading"><div><h2 id="review-queue-title">{kind==='report'?'Månadsrapporter att kontrollera':'Underlag att granska'}</h2><p>{kind==='report'?'Rapportkälla registrerad, försäljningskontering ännu inte godkänd. Verifiera i kundvyn.':'Dokument som kan granskas nu. Pågående AI-tolkning visas inte här.'}</p></div><button type="button" className="portal-minor-action" onClick={()=>setRevision(v=>v+1)} disabled={loading}>Uppdatera</button></div>
      <div className="agency-customer-controls agency-queue-controls">
        <label><span>Sök kund eller underlag</span><input type="search" maxLength={160} value={search} placeholder="Företag, e-post, leverantör eller filnamn" onChange={e=>update({search:e.target.value})}/></label>
        <label><span>Bokföringsperiod</span><select value={month} onChange={e=>update({month:e.target.value})}><option value="all">Alla perioder</option><option value="unassigned">Månad saknas</option>{months.map(m=><option key={m} value={m}>{agencyMonthLabel(m)}</option>)}</select></label>
        {(search||month!=='all'||kind!=='all')&&<button type="button" className="portal-minor-action" onClick={()=>onFilters(defaultQueueFilters)}>Rensa filter</button>}
      </div>
      {error&&<p className="portal-feedback portal-feedback-error" role="alert">{error} <button className="portal-minor-action" type="button" onClick={()=>setRevision(v=>v+1)}>Försök igen</button></p>}
      {loading&&<p role="status" className="portal-muted">Hämtar granskningskö …</p>}
      {data&&<><p className="agency-customer-result" role="status">{data.total} {kind==='report'?'rapporter':'underlag'} i urvalet</p>
        {data.rows.length===0?<p className="agency-portal-empty">{data.total>0?'Inga uppgifter på denna sida. Gå tillbaka till föregående sida.':'Inget att hantera i detta urval.'}</p>:<div className="agency-table-wrap"><table className="agency-table agency-queue-table"><thead><tr><th>Kund / underlag</th><th>Period</th><th>Belopp</th><th>Mottaget</th><th>Åtgärd</th></tr></thead><tbody>{data.rows.map(row=><tr key={row.kind+':'+row.id}>
          <td><strong>{row.customerName}</strong><span className="agency-client-contact">{row.kind==='report'?'Åkarnet · Månadsrapport':(row.kind==='receipt'?'Kvitto':row.kind==='invoice'?'Faktura':'Övrigt')+' · '+(row.supplier||row.fileName)}</span>{row.kind!=='report'&&row.supplier&&<span className="agency-client-email">{row.fileName}</span>}{row.placement&&<span className="agency-placement-badge">Placerad automatiskt: {row.placement}</span>}</td>
          <td>{periodLabel(row.period)}</td><td>{row.grossAmount==null?'–':row.grossAmount.toLocaleString('sv-SE',{minimumFractionDigits:2,maximumFractionDigits:2})+' '+(row.currency??'')}</td><td>{dateFormat.format(new Date(row.createdAt))}</td>
          <td><button type="button" className="agency-workspace-open" onClick={()=>onOpen(row,data.total)}>{row.kind==='report'?'Kontrollera':'Granska'} <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" aria-hidden="true"><path d="m9 6 6 6-6 6"/></svg></button></td>
        </tr>)}</tbody></table></div>}
        {(page>0||data.total>25)&&<div className="agency-customer-pagination"><button type="button" className="portal-minor-action" disabled={page===0} onClick={()=>update({page:page-1})}>Föregående</button><span>Sida {page+1} av {Math.max(1,Math.ceil(data.total/25))}</span><button type="button" className="portal-minor-action" disabled={(page+1)*25>=data.total} onClick={()=>update({page:page+1})}>Nästa</button></div>}
      </>}
      <p className="agency-period-footnote">Granskning av dokumentuppgifter, konteringsgodkännande och bokföring är separata steg.</p>
    </section>
  </>;
}
