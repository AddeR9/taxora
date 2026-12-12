import { useEffect, useState } from 'react';
import { agencyApi } from '@/features/agency-portal/agencyApi';
import type { AgencyClient, AgencyMonthRow } from '@/features/agency-portal/agencyApi';

export type CustomerFilter = 'all' | 'missing' | 'pending' | 'received' | 'review';
const filterLabels: Record<CustomerFilter, string> = {
  all:'Alla kunder', missing:'Rapport saknas', pending:'Rapport ej klar', received:'Rapport mottagen', review:'Att granska'
};
const reportLabels: Record<AgencyMonthRow['reportState'], string> = {
  missing:'Rapport saknas', pending:'Rapport ej klar', received:'Rapport mottagen', failed:'Rapport misslyckad'
};
const format = new Intl.DateTimeFormat('sv-SE',{month:'long',year:'numeric',timeZone:'UTC'});
const periodKey = (date: Date) => date.toISOString().slice(0,7);

// Match the customer portal's closed months: Swedish calendar, current year plus two previous years.
export function agencyMonths(now = new Date()): string[] {
  const parts = new Intl.DateTimeFormat('en-GB',{year:'numeric',month:'numeric',timeZone:'Europe/Stockholm'}).formatToParts(now);
  const year=Number(parts.find(p=>p.type==='year')?.value), month=Number(parts.find(p=>p.type==='month')?.value);
  return Array.from({length:24+month-1},(_,i)=>periodKey(new Date(Date.UTC(year,month-2-i,1))));
}
export const agencyMonthLabel=(month:string)=>format.format(new Date(month+'-01T00:00:00Z'));

export function AgencyMonthlyRegister({clients,month,onMonth,query,onQuery,filter,onFilter,preview,onOpen,onInvite,onAll}: {
  clients:AgencyClient[]; month:string; onMonth:(value:string)=>void; query:string; onQuery:(value:string)=>void;
  filter:CustomerFilter; onFilter:(value:CustomerFilter)=>void; preview:boolean;
  onOpen:(client:AgencyClient)=>void; onInvite:()=>void; onAll:()=>void;
}) {
  const [snapshot,setSnapshot]=useState<{month:string;rows:AgencyMonthRow[];clientKey:string}|null>(null);
  const [error,setError]=useState('');
  const [loading,setLoading]=useState(true);
  const [revision,setRevision]=useState(0);
  const [page,setPage]=useState(0);
  const clientKey=JSON.stringify(clients.map(c=>c.organizationId).sort());
  useEffect(()=>{
    let active=true;
    setLoading(true);setError('');setSnapshot(null);
    agencyApi.monthlyOverview(month).then(rows=>{if(active)setSnapshot({month,rows,clientKey});})
      .catch(e=>{if(active)setError(e instanceof Error?e.message:'Kunde inte hämta månadsstatus.');})
      .finally(()=>{if(active)setLoading(false);});
    return()=>{active=false;};
  },[month,revision,clientKey]);
  const rows=snapshot?.month===month&&snapshot.clientKey===clientKey?snapshot.rows:null;
  const byOrg=new Map(rows?.map(r=>[r.organizationId,r])??[]);
  const known=clients.flatMap(c=>{const row=byOrg.get(c.organizationId);return row?[row]:[];});
  const allKnown=rows!==null&&known.length===clients.length;
  const stats=[
    {label:'Aktiva kunder',value:clients.length,filter:'all'},
    {label:'Rapport mottagen',value:known.filter(r=>r.reportState==='received').length,filter:'received'},
    {label:'Saknade rapporter',value:known.filter(r=>r.reportState==='missing').length,filter:'missing'},
    {label:'Underlag att granska',value:known.reduce((sum,r)=>sum+r.toReview,0),filter:'review'}
  ] as const;
  const needle=query.trim().toLocaleLowerCase('sv-SE');
  const filtered=clients.filter(c=>{
    const matches=[c.organizationName,c.contactName,c.email].some(s=>s?.toLocaleLowerCase('sv-SE').includes(needle));
    if(!matches)return false;
    const r=byOrg.get(c.organizationId);
    if(filter==='all')return true;
    if(!r)return false;
    if(filter==='review')return r.toReview>0;
    if(filter==='pending')return r.reportState==='failed'||r.reportState==='pending';
    return r.reportState===filter;
  }).sort((a,b)=>a.organizationName.localeCompare(b.organizationName,'sv-SE')||a.email.localeCompare(b.email,'sv-SE'));
  const pageSize=preview?5:25;
  const pageCount=Math.max(1,Math.ceil(filtered.length/pageSize));
  const currentPage=preview?0:Math.min(page,pageCount-1);
  const visible=filtered.slice(currentPage*pageSize,(currentPage+1)*pageSize);
  const selectFilter=(value:CustomerFilter)=>{onFilter(value);setPage(0);};
  const reset=()=>{onQuery('');selectFilter('all');};
  return <>
    <section className="agency-month-toolbar" aria-label="Gemensam bokföringsperiod">
      <div><strong>Bokföringsperiod</strong><p>Visar samma månad för alla anslutna kunder.</p></div>
      <div className="agency-month-controls"><label className="agency-visually-hidden" htmlFor="agency-month">Månad</label><select id="agency-month" value={month} onChange={e=>{onMonth(e.target.value);setPage(0);}}>{agencyMonths().map(m=><option key={m} value={m}>{agencyMonthLabel(m)}</option>)}</select>
      <button type="button" className="portal-minor-action" disabled={loading} onClick={()=>setRevision(v=>v+1)}>Uppdatera</button></div>
    </section>
    {loading&&<p className="portal-muted" role="status">Hämtar månadsstatus …</p>}
    {error&&<p role="alert" className="portal-feedback portal-feedback-error">{error} <button type="button" className="portal-minor-action" onClick={()=>setRevision(v=>v+1)}>Försök igen</button></p>}
    {!loading&&!error&&rows&&!allKnown&&<p className="portal-feedback" role="status">Status saknas för vissa kunder. Uppdatera sidan för att hämta aktuella kundkopplingar.</p>}
    <div className="agency-month-stats" aria-label="Månadsöversikt">
      {stats.map(stat=><button key={stat.filter} type="button" className="agency-portal-stat agency-workspace-stat" aria-pressed={filter===stat.filter} disabled={stat.filter!=='all'&&!allKnown} onClick={()=>{onQuery('');selectFilter(stat.filter);}}><span>{stat.label}</span><strong>{stat.filter==='all'||allKnown?stat.value:'–'}</strong><span className="agency-workspace-stat-action">Visa kunder</span></button>)}
    </div>
    <section className="agency-portal-panel agency-workspace-panel" aria-labelledby="my-clients-title">
      <div className="agency-portal-section-heading"><div><h2 id="my-clients-title">{preview?'Mina taxikunder':'Kundregister'}</h2><p>{agencyMonthLabel(month)} · {clients.length} anslutna kunder</p></div>
        <button className="agency-primary" type="button" onClick={onInvite}>+ Bjud in kund</button></div>
      <div className="agency-customer-controls">
        <label><span>Sök kund</span><input type="search" value={query} placeholder="Företagsnamn, kontakt eller e-post" onChange={e=>{onQuery(e.target.value);setPage(0);}}/></label>
        <label><span>Status</span><select value={filter} onChange={e=>selectFilter(e.target.value as CustomerFilter)}>{Object.entries(filterLabels).map(([id,label])=><option value={id} key={id}>{label}</option>)}</select></label>
        {(query||filter!=='all')&&<button type="button" className="portal-minor-action" onClick={reset}>Rensa filter</button>}
      </div>
      <p className="agency-customer-result" role="status">{filter!=='all'&&!allKnown?'Månadsstatus är inte fullständigt tillgänglig.':filtered.length+' av '+clients.length+' kunder'}</p>
      {clients.length===0?<p className="agency-portal-empty">Inga anslutna taxikunder ännu.</p>:filter!=='all'&&!allKnown?<p className="agency-portal-empty">Välj Alla kunder eller uppdatera månadsstatus för att filtrera.</p>:visible.length===0?<p className="agency-portal-empty">Inga kunder matchar sökningen och filtret.</p>:
        <div className="agency-table-wrap"><table className="agency-table agency-customer-table">
          <thead><tr><th>Kund</th><th>Månadsrapport</th><th>Granskning</th><th>Åtgärd</th></tr></thead>
          <tbody>{visible.map(client=>{const row=byOrg.get(client.organizationId);return <tr key={client.organizationId}>
            <td><strong>{client.organizationName}</strong>{client.contactName&&<span className="agency-client-contact">{client.contactName}</span>}{client.email!==client.organizationName&&<span className="agency-client-email">{client.email}</span>}</td>
            <td><span className={'agency-period-status '+(row?.reportState==='received'?'':row?'is-pending':'')}>{row?reportLabels[row.reportState]:loading?'Hämtar …':'Status saknas'}</span>{row&&row.reportCount>1&&<small className="agency-customer-meta">{row.receivedCount} av {row.reportCount} mottagna</small>}</td>
            <td>{row?<><strong className="agency-customer-progress">{row.total?row.reviewed+' av '+row.total+' granskade':'Inga dokument'}</strong>{row.total>0&&<progress aria-label="Granskade dokument" value={row.reviewed} max={row.total}/>}<small className="agency-customer-meta">{row.toReview>0?row.toReview+' att granska':row.analyzing>0?row.analyzing+' analyseras':row.total>0?row.posted+' konterade':''}</small></>:<span>–</span>}</td>
            <td><button className="agency-workspace-open" type="button" onClick={()=>onOpen(client)}>Visa underlag <svg width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" aria-hidden="true"><path d="m9 6 6 6-6 6"/></svg></button></td>
          </tr>;})}</tbody>
        </table></div>}
      {preview&&filtered.length>0&&<button type="button" className="portal-minor-action agency-workspace-all" onClick={onAll}>Visa kundregister ({filtered.length})</button>}
      {!preview&&pageCount>1&&!(filter!=='all'&&!allKnown)&&<div className="agency-customer-pagination"><button type="button" className="portal-minor-action" disabled={currentPage===0} onClick={()=>setPage(currentPage-1)}>Föregående</button><span>Sida {currentPage+1} av {pageCount}</span><button type="button" className="portal-minor-action" disabled={currentPage===pageCount-1} onClick={()=>setPage(currentPage+1)}>Nästa</button></div>}
      <p className="agency-period-footnote">Mottagen rapport betyder att en rapportkälla finns registrerad. Verifiering görs i kundens underlagsvy. Granskade dokument är inte bokförda.</p>
    </section>
  </>;
}
