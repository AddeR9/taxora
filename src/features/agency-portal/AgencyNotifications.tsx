import { useCallback, useEffect, useRef, useState } from 'react';
import { agencyApi } from '@/features/agency-portal/agencyApi';
import type { AgencyNotice, AgencyNoticePage, AgencyNoticePreferences } from '@/features/agency-portal/agencyApi';
import { agencyMonthLabel } from '@/features/agency-portal/AgencyMonthlyRegister';
import { PushSettings } from '@/features/push/PushSettings';
import type { usePushSettings } from '@/features/push/PushSettings';

const dateFormat=new Intl.DateTimeFormat('sv-SE',{dateStyle:'medium',timeStyle:'short',timeZone:'Europe/Stockholm'});
export function useAgencyNotices(enabled:boolean){
  const [unreadCount,setUnreadCount]=useState<number|null>(null);
  const refresh=useCallback(async()=>{
    if(!enabled)return;
    try{const data=await agencyApi.notifications(true);setUnreadCount(data.unreadCount);}
    catch{setUnreadCount(null);}
  },[enabled]);
  useEffect(()=>{
    if(!enabled){setUnreadCount(null);return;}
    void refresh();
    const timer=window.setInterval(()=>void refresh(),60000);
    const visible=()=>{if(document.visibilityState==='visible')void refresh();};
    document.addEventListener('visibilitychange',visible);
    return()=>{window.clearInterval(timer);document.removeEventListener('visibilitychange',visible);};
  },[enabled,refresh]);
  return {unreadCount,refresh};
}
function noticeTitle(n:AgencyNotice){
  if(n.kind==='request')return 'Ny kundförfrågan';
  if(n.kind==='report')return 'Månadsrapport mottagen';
  return n.count===1?'Nytt bokföringsunderlag':n.count+' nya bokföringsunderlag';
}
export function AgencyNoticeList({onOpen,onChanged}:{onOpen:(n:AgencyNotice)=>void;onChanged:()=>Promise<void>}){
  const [unread,setUnread]=useState(true);
  const [page,setPage]=useState(0);
  const [snapshot,setSnapshot]=useState<AgencyNoticePage|null>(null);
  const [loading,setLoading]=useState(true);
  const [busy,setBusy]=useState(false);
  const [error,setError]=useState('');
  const [revision,setRevision]=useState(0);
  const locked=useRef(false);
  useEffect(()=>{
    let live=true;
    setLoading(true);setSnapshot(null);setError('');
    agencyApi.notifications(unread,page).then(d=>{if(live)setSnapshot(d);})
      .catch(e=>{if(live)setError(e instanceof Error?e.message:'Notiserna kunde inte hämtas.');})
      .finally(()=>{if(live)setLoading(false);});
    return()=>{live=false;};
  },[unread,page,revision]);
  const read=async(n?:AgencyNotice)=>{
    if(!snapshot||locked.current)return;
    locked.current=true;setBusy(true);setError('');
    try{
      await agencyApi.readNotifications(snapshot.through,n?.groupKey??null);
      await onChanged();
      if(n){onOpen(n);return;}
      setPage(0);setRevision(r=>r+1);
    }catch(e){setError(e instanceof Error?e.message:'Lässtatus kunde inte sparas.');}
    finally{locked.current=false;setBusy(false);}
  };
  return <section className="agency-notice-panel" aria-label="Notishistorik">
    <div className="agency-notice-tabs" role="group" aria-label="Filtrera notiser">
      <button type="button" aria-pressed={unread} disabled={busy} onClick={()=>{setUnread(true);setPage(0);}}>Olästa{snapshot?' ('+snapshot.unreadCount+')':''}</button>
      <button type="button" aria-pressed={!unread} disabled={busy} onClick={()=>{setUnread(false);setPage(0);}}>Alla</button>
    </div>
    <div className="agency-notice-toolbar"><button type="button" className="portal-minor-action" disabled={busy||loading} onClick={()=>setRevision(r=>r+1)}>Uppdatera</button><button type="button" className="portal-minor-action" disabled={busy||loading||!snapshot?.unreadCount} onClick={()=>void read()}>Markera alla som lästa</button></div>
    {error&&<p role="alert" className="portal-feedback portal-feedback-error">{error}</p>}
    {loading&&<p role="status">Hämtar notiser …</p>}
    {snapshot&&<>{snapshot.rows.length===0?<div className="agency-notice-empty"><strong>{unread?'Du är ikapp!':'Inga notiser'}</strong><p>{unread?'Du har inga olästa notiser i detta urval.':'Händelser hos dina kunder visas här.'}</p></div>:
      <ul className="agency-notice-list">{snapshot.rows.map(n=><li key={n.groupKey}><button type="button" disabled={busy} onClick={()=>void read(n)} className={n.unreadCount?'is-unread':''}>
        <span className="agency-notice-symbol" aria-hidden="true">{n.kind==='request'?'＋':n.kind==='report'?'▤':'▧'}</span>
        <span className="agency-notice-content"><strong>{noticeTitle(n)}</strong><span>{n.customerName}{n.period?' · '+agencyMonthLabel(n.period.slice(0,7)):''}</span><small>{dateFormat.format(new Date(n.createdAt))}{n.unreadCount?' · Oläst':''}{n.kind==='request'&&n.linkStatus!=='pending_agency'&&n.linkStatus!=='pending_email'?' · Besvarad':''}</small></span>
        {n.unreadCount>0&&<span className="agency-notice-dot" aria-label="Oläst"/>}
      </button></li>)}</ul>}
      {(page>0||snapshot.total>25)&&<div className="agency-customer-pagination"><button type="button" disabled={busy||page===0} className="portal-minor-action" onClick={()=>setPage(p=>p-1)}>Föregående</button><span>Sida {page+1} av {Math.max(1,Math.ceil(snapshot.total/25))}</span><button type="button" disabled={busy||(page+1)*25>=snapshot.total} className="portal-minor-action" onClick={()=>setPage(p=>p+1)}>Nästa</button></div>}
    </>}
    <small className="agency-notice-retention">Historik i 90 dagar. Att läsa en notis ändrar inte underlagen.</small>
  </section>;
}
export function AgencyNoticeSettings({push}:{push:ReturnType<typeof usePushSettings>}){
  const [value,setValue]=useState<AgencyNoticePreferences|null>(null);
  const [busy,setBusy]=useState(false);
  const [error,setError]=useState('');
  const [saved,setSaved]=useState(false);
  const [attempt,setAttempt]=useState(0);
  useEffect(()=>{
    let live=true;setError('');
    agencyApi.noticePreferences().then(v=>{if(live)setValue(v);}).catch(e=>{if(live)setError(e instanceof Error?e.message:'Inställningarna kunde inte hämtas.');});
    return()=>{live=false;};
  },[attempt]);
  const choices:[keyof AgencyNoticePreferences,string,string][]=[
    ['requests','Nya kundförfrågningar','När ett företag vill ansluta till byrån.'],
    ['reports','Nya månadsrapporter','När en rapportkälla har mottagits.'],
    ['documents','Nya bokföringsunderlag','Samlas per kund i 15-minutersintervall.']
  ];
  const save=async()=>{
    if(!value||busy)return;
    setBusy(true);setError('');setSaved(false);
    try{setValue(await agencyApi.saveNoticePreferences(value));setSaved(true);}
    catch(e){setError(e instanceof Error?e.message:'Inställningarna kunde inte sparas.');}
    finally{setBusy(false);}
  };
  return <section className="agency-notice-settings">
    <PushSettings state={push} audience="agency"/>
    <h3>Vilka pushnotiser vill du få?</h3>
    <p>Notisklockan visar alla händelser även när pushnotiser är avstängda. Spara dina val och aktivera notiser på enheten.</p>
    {error&&<p role="alert" className="portal-feedback portal-feedback-error">{error}</p>}
    {!value?<button type="button" className="portal-minor-action" onClick={()=>setAttempt(a=>a+1)}>Hämta inställningar igen</button>:<>
      <fieldset disabled={busy} className="agency-notice-choices">{choices.map(([key,label,description])=><label key={key}><span><strong>{label}</strong><small>{description}</small></span><input type="checkbox" checked={value[key]} onChange={e=>{setSaved(false);setValue(old=>old?{...old,[key]:e.target.checked}:old);}}/></label>)}</fieldset>
      <button type="button" className="agency-primary" disabled={busy} onClick={()=>void save()}>{busy?'Sparar …':'Spara notisinställningar'}</button>
      {saved&&<p role="status">Inställningarna har sparats för ditt konto.</p>}
    </>}
  </section>;
}
