import {AccountRules} from './AccountRules';
import {PlacementKnowledge} from './PlacementKnowledge';
import {ExpenseDiscoveryQueue} from './ExpenseDiscoveryQueue';
import { useEffect, useState } from 'react';
import type { ReactNode } from 'react';
import { logout } from '@/features/auth/authApi';
import '@/features/admin/admin-portal.css';
import { BankIntakeWorkbench } from '@/features/admin/BankIntakeWorkbench';
import { AdminDocumentDetail, diagnosticLabel } from '@/features/admin/AdminDocumentDetail';
import { AdminExceptionDetail, CorrectionHistory, type CorrectionRow } from '@/features/admin/AdminExceptionDetail';

type Section = 'overview' | 'organizations' | 'agencies' | 'exceptions' | 'corrections' | 'documents' | 'bank-intake' | 'expense-discovery' | 'account-rules' | 'placement-knowledge';
type Overview = { organizations: number; agencies: number; documents: number; failedDocuments: number; interpreted:number; analysisFailed:number; interpretationRate:number|null; adminAction:number; ownerAction:number; specialReview:number; processing:number; agencyWork?:number; attention:Entry[]; placementReview?:number|null; placementSuggestions?:number|null };
type Entry = { id: string; name?: string; status?: string; createdAt: string; members?: number; documents?: number; clients?: number; organization?: string; organizationId?: string; agency?: string | null; kind?: string; fileName?: string; period?: string | null; analysisState?: string; postingHintState?: string | null; supplier?: string | null; issues?: string[]; work?: string; primaryIssue?: string };
type ProblemGroup = {key:string;supplier:string;kind:string;issue:string;count:number};
type Page = { items: Entry[]; total: number; page: number; groups?:ProblemGroup[];groupCount?:number };
type HistoryPage = { items: CorrectionRow[]; total: number; page: number };
const sections: { key: Section; label: string }[] = [
  { key: 'overview', label: 'Översikt' }, { key: 'documents', label: 'Avvikelser' }, {key:'bank-intake',label:'Bankfiler'},
  { key: 'organizations', label: 'Företagare' }, { key: 'agencies', label: 'Redovisningsbyråer' },
  {key:'placement-knowledge',label:'Kunskapsdatabas'},
  {key:'corrections',label:'Åtgärdshistorik'}, {key:'account-rules',label:'Kontoregler'}, {key:'expense-discovery',label:'Nya kostnadstyper'},
  { key: 'exceptions', label: 'Avvikelsehantering' },
];
// Daily work first; rarely used tools are collapsed under "Mer".
const navGroups:{title:string|null;items:Section[];more?:boolean}[]=[
  {title:null,items:['overview','documents','bank-intake']},
  {title:'Kunder',items:['organizations','agencies']},
  {title:'Lärande',items:['placement-knowledge']},
  {title:'Mer',items:['corrections','account-rules','expense-discovery'],more:true},
];
const statuses: Record<string, string> = { active: 'Aktiv', pending_review: 'Väntar på granskning', needs_details: 'Uppgifter saknas', complete: 'Komplett', approved: 'Godkänd', failed: 'Misslyckad' };
const workLabels:Record<string,string>={admin_action:'Adminåtgärd',owner_action:'Inväntar företagare',special_review:'Särskild bedömning',processing:'Bearbetas',agency:'Hos redovisningsbyrå',none:'Ingen identifierad åtgärd'};
const workViews = [
  {key:'admin_action',label:'Behöver åtgärdas',description:'Underlag som Taxora inte kunde hantera. Kontera och gör klart, eller rätta tolkningen.'},
  {key:'special_review',label:'Särskild bedömning',description:'Bokföringsfrågor som kräver bedömning, till exempel lån. Kontera manuellt.'},
  {key:'agency',label:'Hos redovisningsbyrå',description:'Kunder med redovisningsbyrå. Byrån konterar och godkänner normalt. Du kan hjälpa till vid behov.'},
  {key:'owner_action',label:'Inväntar företagare',description:'Företagaren behöver komplettera. Ingen adminåtgärd just nu.'},
  {key:'processing',label:'Bearbetas',description:'Analys pågår. Ingen åtgärd ännu.'},
  {key:'all',label:'Alla underlag',description:'Sök i samtliga aktiva underlag, även utan avvikelse.'}
];
const formatDate = (date: string) => new Date(date).toLocaleDateString('sv-SE');

export function AdminPortal({ brand, onLogout, role }: { brand: ReactNode; onLogout: () => void; role: 'support' | 'superadmin' }) {
  const [section, setSection] = useState<Section>(role === 'support' ? 'exceptions' : 'overview');
  const [overview, setOverview] = useState<Overview | null>(null);
  const [data, setData] = useState<Page | null>(null);
  const [history,setHistory]=useState<HistoryPage|null>(null);
  const [feedback,setFeedback]=useState('');
  const [advance,setAdvance]=useState(false);
  const [failure, setFailure] = useState('all');
  const [problem,setProblem]=useState('');
  const [legacyDetail,setLegacyDetail]=useState(false);
  const [selectedException, setSelectedException] = useState<string | null>(null);
  const [search, setSearch] = useState('');
  const [query, setQuery] = useState('');
  const [page, setPage] = useState(1);
  const [refresh, setRefresh] = useState(0);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');
  const [denied, setDenied] = useState(false);
  const [signingOut, setSigningOut] = useState(false);
  useEffect(() => {
    const controller = new AbortController();
    setLoading(true); setError(''); setData(null); setHistory(null);
    if(section==='account-rules'||section==='bank-intake'||section==='expense-discovery'||section==='placement-knowledge'){setLoading(false);return ()=>controller.abort();}
    const params = new URLSearchParams({ q: query, page: String(page), failure: failure === 'all' ? '' : failure, state: failure, problem: section==='documents'?problem:'' });
    fetch('/api/admin/' + section + '?' + params, { credentials: 'include', cache: 'no-store', signal: controller.signal })
      .then(async response => {
        if (controller.signal.aborted) return;
        if ([401, 403, 404].includes(response.status)) {
          setDenied(true); setOverview(null); throw new Error('Du har inte behörighet till Taxora Admin eller så är förhandsversionen inte aktiverad.');
        }
        if (!response.ok) throw new Error('Kunde inte hämta uppgifterna. Försök igen.');
        const result = await response.json();
        if (controller.signal.aborted) return;
        setDenied(false);
        if (section === 'overview') setOverview(result as Overview); else if(section==='corrections')setHistory(result as HistoryPage); else setData(result as Page);
      })
      .catch(cause => { if (!controller.signal.aborted) setError(cause instanceof Error ? cause.message : 'Ett fel inträffade.'); })
      .finally(() => { if (!controller.signal.aborted) setLoading(false); });
    return () => controller.abort();
  }, [section, query, page, refresh, failure, problem]);

  useEffect(()=>{if(advance&&data&&section==='exceptions'){setSelectedException(data.items[0]?.id??null);setAdvance(false);}},[advance,data,section]);
  const changeSection = (next: Section) => { setAdvance(false);setFeedback(''); setSection(next); setSelectedException(null); setLegacyDetail(false); setProblem(''); setFailure(next==='documents'?'admin_action':'all'); setQuery(''); setSearch(''); setPage(1); setData(null); setLoading(true); setRefresh(x => x + 1); };
  const openWork=(state:string,id?:string)=>{changeSection('documents');setFailure(state);if(id)setSelectedException(id);};
  const signOut = async () => {
    setSigningOut(true);
    try { await logout(); onLogout(); }
    catch { setError('Utloggningen misslyckades. Försök igen.'); setSigningOut(false); }
  };
  return <div className="taxora-admin">
    <header className="taxora-admin-header">{brand}<span>{role === 'superadmin' ? 'Superadmin' : 'Support'} · Förhandsversion</span><button type="button" disabled={signingOut} onClick={signOut}>Logga ut</button></header>
    <div className="taxora-admin-layout">
      {!denied && <nav aria-label="Adminnavigation">{role==='superadmin'?navGroups.map(group=>{
        const buttons=group.items.map(key=><button type="button" key={key} aria-current={section === key ? 'page' : undefined} onClick={() => changeSection(key)}>{sections.find(s=>s.key===key)!.label}</button>);
        return group.more?<details key={group.title} className="taxora-admin-nav-more" open={group.items.includes(section)||undefined}><summary>{group.title}</summary>{buttons}</details>
          :<div key={group.title??'main'} className="taxora-admin-nav-group">{group.title&&<span>{group.title}</span>}{buttons}</div>;
      }):<button type="button" aria-current="page" onClick={() => changeSection('exceptions')}>Avvikelsehantering</button>}</nav>}
      <main>
        <div className="taxora-admin-heading"><div><p>Intern arbetsyta · Staging</p><h1>{denied ? 'Åtkomst nekad' : sections.find(item => item.key === section)?.label}</h1></div><button type="button" disabled={loading} onClick={() => {setSelectedException(null);setLegacyDetail(false);setRefresh(x => x + 1);}}>Uppdatera</button></div>
        {feedback && <p className="support-feedback" role="status">{feedback}</p>}
        {error && <p role="alert" className="taxora-admin-error">{error}</p>}
        {loading && <p role="status">Hämtar uppgifter…</p>}
        {!denied&&section==='account-rules'&&role==='superadmin'&&<AccountRules key={refresh}/>}
        {!denied&&section==='placement-knowledge'&&role==='superadmin'&&<PlacementKnowledge key={refresh}/>}
        {!denied&&section==='expense-discovery'&&role==='superadmin'&&<ExpenseDiscoveryQueue key={refresh}/>}
        {!denied&&section==='bank-intake'&&role==='superadmin'&&<BankIntakeWorkbench key={refresh}/>}
        {!denied && !loading && !error && section === 'overview' && overview && <div className="taxora-admin-dashboard">
          <p className="taxora-admin-muted">Aktiva underlag · alla perioder</p>
          <div className="taxora-admin-kpis">
            <button type="button" onClick={()=>openWork('all')}><span>AI-tolkningar slutförda</span><strong>{overview.interpreted.toLocaleString('sv-SE')}</strong><small>Av {overview.documents.toLocaleString('sv-SE')} aktiva underlag</small></button>
            <div><span>AI-tolkning slutförd utan tekniskt fel</span><strong>{overview.interpretationRate==null?'–':overview.interpretationRate.toLocaleString('sv-SE')+' %'}</strong><small>{overview.analysisFailed} misslyckade · ej mått på bokföringskvalitet</small></div>
            <button type="button" className={overview.adminAction?'taxora-kpi-attention':''} onClick={()=>openWork('admin_action')}><span>Behöver adminåtgärd</span><strong>{overview.adminAction}</strong><small>Öppna arbetslistan</small></button>
            <button type="button" onClick={()=>openWork('owner_action')}><span>Inväntar företagare</span><strong>{overview.ownerAction}</strong><small>Ingen adminåtgärd i nuläget</small></button>
            {overview.placementReview!=null&&<button type="button" className={overview.placementReview?'taxora-kpi-attention':''} onClick={()=>changeSection('placement-knowledge')}><span>Kunskapsdatabas att se över</span><strong>{overview.placementReview}</strong><small>Flera företag har svarat att placeringen inte stämmer</small></button>}
            {!!overview.placementSuggestions&&<button type="button" className="taxora-kpi-attention" onClick={()=>changeSection('placement-knowledge')}><span>Regelförslag från byråer</span><strong>{overview.placementSuggestions}</strong><small>Väntar på ditt godkännande</small></button>}
          </div>
          <section className="taxora-admin-panel taxora-admin-attention"><div className="taxora-admin-section-heading"><h2>Ärenden som kräver din uppmärksamhet</h2><button type="button" onClick={()=>openWork('admin_action')}>Visa alla ({overview.adminAction})</button></div>
          {!overview.attention.length?<p role="status">Inga identifierade adminärenden just nu.</p>:overview.attention.map(item=><button type="button" className="taxora-admin-action-row" key={item.id} onClick={()=>openWork('admin_action',item.id)}><span className="taxora-admin-action-dot" aria-hidden="true">!</span><span><strong>{item.supplier||item.fileName}</strong><small>{item.organization} · {item.period?.slice(0,7)??'Okänd period'}</small><small>{(item.issues??[]).map(diagnosticLabel).join(' · ')}</small></span><span aria-hidden="true">›</span></button>)}</section>
          <div className="taxora-admin-secondary">
            <button type="button" onClick={()=>openWork('special_review')}>Särskild bokföringsbedömning <strong>{overview.specialReview}</strong></button>
            {overview.agencyWork!=null&&<button type="button" onClick={()=>openWork('agency')}>Hos redovisningsbyrå <strong>{overview.agencyWork}</strong></button>}
            <button type="button" onClick={()=>openWork('processing')}>Bearbetas <strong>{overview.processing}</strong></button>
            <button type="button" onClick={()=>changeSection('organizations')}>Registrerade företag <strong>{overview.organizations}</strong></button>
            <button type="button" onClick={()=>changeSection('agencies')}>Redovisningsbyråer <strong>{overview.agencies}</strong></button>
          </div>
        </div>}
        {!denied && section==='documents' && !selectedException && <section className="taxora-admin-triage">
          <div className="taxora-admin-work-filters" aria-label="Arbetslistor">{workViews.map(v=><button type="button" key={v.key} aria-pressed={failure===v.key} onClick={()=>{setFailure(v.key);setProblem('');setPage(1);}}>{v.label}</button>)}</div>
          <p className="taxora-admin-muted">{workViews.find(v=>v.key===failure)?.description}</p>
        </section>}
        {!denied && section !== 'overview' && section !== 'corrections' && section!=='account-rules'&&section!=='bank-intake'&&section!=='expense-discovery' && !selectedException && <form className="taxora-admin-search" onSubmit={event => { event.preventDefault(); setPage(1);setProblem(''); setQuery(search.trim()); }}><label>{section==='documents'?'Sök företag, leverantör eller fil':'Sök på namn'}<input value={search} maxLength={100} onChange={event => setSearch(event.target.value)} /></label>{section === 'exceptions' && <label>Feltyp<select value={failure} onChange={e=>{setPage(1);setFailure(e.target.value);}}><option value="all">Alla fel</option><option value="analysis">Dokumenttolkning</option><option value="posting">Konteringsförslag</option></select></label>}<button type="submit">Sök</button></form>}
        {!denied && !loading && !error && section==='documents' && selectedException && (legacyDetail
          ? <AdminExceptionDetail key={selectedException} id={selectedException} canCorrect={role==='superadmin'} onBack={()=>setLegacyDetail(false)} onCorrected={message=>{setFeedback(message);setSelectedException(null);setLegacyDetail(false);setPage(1);setRefresh(x=>x+1);}}/>
          : <AdminDocumentDetail key={selectedException} id={selectedException} onBack={()=>{setSelectedException(null);setRefresh(x=>x+1);}} onCorrect={()=>setLegacyDetail(true)}/>)}
        {!denied && !loading && !error && section==='documents' && !selectedException && failure==='admin_action' && data && <section className="taxora-admin-panel taxora-admin-problem-groups">
          <div className="taxora-admin-section-heading"><h2>Problemgrupper</h2><span className="taxora-admin-muted">{data.groupCount??0} grupper</span></div>
          <p className="taxora-admin-muted">Liknande symptom per leverantör och dokumenttyp, inte verifierade grundorsaker. Undersök ett exempel innan en generell ändring görs.</p>
          {!data.groups?.length?<p>Inga identifierade adminproblem.</p>:<div className="taxora-admin-group-grid">{data.groups.map(g=><button type="button" key={g.key} aria-pressed={problem===g.key} onClick={()=>{setProblem(old=>old===g.key?'':g.key);setPage(1);}}><span><strong>{g.supplier}</strong><small>{diagnosticLabel(g.issue)} · {g.kind==='invoice'?'Faktura':g.kind==='receipt'?'Kvitto':'Övrigt'}</small></span><strong>{g.count}</strong></button>)}</div>}
          {(data.groupCount??0)>20&&<p className="taxora-admin-muted">Visar de 20 största grupperna. Sök på leverantör för fler.</p>}
          {problem&&<button type="button" onClick={()=>{setProblem('');setPage(1);}}>Visa alla problem</button>}
        </section>}
        {!denied && !loading && !error && section === 'exceptions' && (selectedException
          ? <AdminExceptionDetail key={selectedException} id={selectedException} canCorrect={role==='superadmin'} onBack={()=>setSelectedException(null)} onCorrected={message=>{setFeedback(message);setSelectedException(null);setPage(1);setAdvance(true);setRefresh(x=>x+1);}}
              onPrevious={data && data.items.findIndex(x=>x.id===selectedException)>0 ? ()=>setSelectedException(data.items[data.items.findIndex(x=>x.id===selectedException)-1].id) : undefined}
              onNext={data && data.items.findIndex(x=>x.id===selectedException)>=0 && data.items.findIndex(x=>x.id===selectedException)<data.items.length-1 ? ()=>setSelectedException(data.items[data.items.findIndex(x=>x.id===selectedException)+1].id) : undefined}/>
          : <p>Verkliga avvikelser i dokumenttolkning och konteringsförslag. Öppna ett ärende för att kontrollera originalet. Endast ej granskade, ej konterade dokument.</p>)}
        {!denied && !loading && !error && section !== 'overview' && section !== 'corrections' && !selectedException && data && <section className="taxora-admin-panel">
          <div className="taxora-admin-section-heading"><h2>{section==='documents'?(problem?'Underlag i vald grupp':workViews.find(v=>v.key===failure)?.label??'Underlag'):'Resultat'}</h2><span className="taxora-admin-muted">{data.total.toLocaleString('sv-SE')} poster</span></div>
          {data.items.length===0 ? <p>{section==='documents'&&failure==='admin_action'?'Inga underlag kräver adminåtgärd.':'Inga poster att visa.'}</p> : section==='documents' ? <div className="taxora-admin-document-list">{data.items.map(item=><button type="button" className="taxora-admin-document-row" key={item.id} onClick={()=>{setLegacyDetail(false);setSelectedException(item.id);}}><span className={'taxora-admin-document-icon '+(item.work==='admin_action'?'is-attention':'')} aria-hidden="true">{item.work==='admin_action'?'!':'▤'}</span><span className="taxora-admin-document-identity"><strong>{item.supplier||item.fileName||item.kind}</strong><small>{item.organization}{item.agency?' · '+item.agency:''} · {item.period?.slice(0,7)??'Okänd period'}</small><small>{item.fileName}</small></span><span className="taxora-admin-document-state"><strong>{workLabels[item.work??'none']??'–'}</strong>{item.issues?.length?<small>{diagnosticLabel(item.primaryIssue??item.issues[0])}{item.issues.length>1?' · +'+(item.issues.length-1)+' ytterligare':''}</small>:null}</span><span className="taxora-admin-document-open">Öppna <span aria-hidden="true">›</span></span></button>)}</div> : <div className="taxora-admin-scroll"><table><thead><tr>{(section === 'exceptions' ? ['Företag', 'Dokument-ID / typ', 'Period', 'Avvikelse', 'Uppladdat'] : ['Namn', 'Status', 'Medlemmar', section === 'agencies' ? 'Aktiva kunder' : 'Dokument', 'Registrerat']).map(label => <th key={label} scope="col">{label}</th>)}</tr></thead><tbody>
            {data.items.map(item => section === 'exceptions' ? <tr key={item.id}><td>{item.organization}</td><td><button type="button" onClick={()=>setSelectedException(item.id)}>Öppna {item.fileName ?? item.kind}</button><small>{item.id}</small></td><td>{item.period?.slice(0, 7) ?? 'Okänd'}</td><td>{[item.analysisState === 'failed' ? 'Dokumenttolkning' : '', item.postingHintState === 'failed' ? 'Konteringsförslag' : ''].filter(Boolean).join(' / ')}</td><td>{formatDate(item.createdAt)}</td></tr> : <tr key={item.id}><td>{item.name}</td><td>{statuses[item.status ?? ''] ?? item.status}</td><td>{item.members}</td><td>{section === 'agencies' ? item.clients : item.documents}</td><td>{formatDate(item.createdAt)}</td></tr>)}
          </tbody></table></div>}
          <div className="taxora-admin-pagination"><button type="button" disabled={page <= 1} onClick={() => setPage(p => p - 1)}>Föregående</button><span>Sida {page} av {Math.max(1, Math.ceil(data.total / 50))}</span><button type="button" disabled={page * 50 >= data.total} onClick={() => setPage(p => p + 1)}>Nästa</button></div>
        </section>}
        {!denied&&!loading&&!error&&section==='corrections'&&history&&<><CorrectionHistory items={history.items}/><div className="taxora-admin-pagination"><button type="button" disabled={page<=1} onClick={()=>setPage(p=>p-1)}>Föregående</button><span>Sida {page} av {Math.max(1,Math.ceil(history.total/50))}</span><button type="button" disabled={page*50>=history.total} onClick={()=>setPage(p=>p+1)}>Nästa</button></div></>}
      </main>
    </div>
  </div>;
}
