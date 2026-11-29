import { useEffect, useState } from 'react';
import type { ReactNode } from 'react';
import { logout } from './authApi';
import './admin-portal.css';
import { AdminDocumentDetail, diagnosticLabel } from './AdminDocumentDetail';
import { AdminExceptionDetail, CorrectionHistory, type CorrectionRow } from './AdminExceptionDetail';

type Section = 'overview' | 'organizations' | 'agencies' | 'exceptions' | 'corrections' | 'documents';
type Overview = { organizations: number; agencies: number; documents: number; failedDocuments: number };
type Entry = { id: string; name?: string; status?: string; createdAt: string; members?: number; documents?: number; clients?: number; organization?: string; organizationId?: string; kind?: string; fileName?: string; period?: string | null; analysisState?: string; postingHintState?: string | null; supplier?: string | null; issues?: string[] };
type Page = { items: Entry[]; total: number; page: number };
type HistoryPage = { items: CorrectionRow[]; total: number; page: number };
const sections: { key: Section; label: string }[] = [
  { key: 'overview', label: 'Översikt' }, { key: 'organizations', label: 'Företagare' },
  { key: 'agencies', label: 'Redovisningsbyråer' }, { key: 'documents', label: 'Underlag' }, { key: 'exceptions', label: 'Avvikelsekö' }, {key:'corrections',label:'Åtgärdshistorik'},
];
const statuses: Record<string, string> = { active: 'Aktiv', pending_review: 'Väntar på granskning', needs_details: 'Uppgifter saknas', complete: 'Komplett', approved: 'Godkänd', failed: 'Misslyckad' };
const formatDate = (date: string) => new Date(date).toLocaleDateString('sv-SE');

export function AdminPortal({ brand, onLogout, role }: { brand: ReactNode; onLogout: () => void; role: 'support' | 'superadmin' }) {
  const [section, setSection] = useState<Section>(role === 'support' ? 'exceptions' : 'overview');
  const [overview, setOverview] = useState<Overview | null>(null);
  const [data, setData] = useState<Page | null>(null);
  const [history,setHistory]=useState<HistoryPage|null>(null);
  const [feedback,setFeedback]=useState('');
  const [advance,setAdvance]=useState(false);
  const [failure, setFailure] = useState('all');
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
    const params = new URLSearchParams({ q: query, page: String(page), failure: failure === 'all' ? '' : failure, state: failure });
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
  }, [section, query, page, refresh, failure]);

  useEffect(()=>{if(advance&&data&&section==='exceptions'){setSelectedException(data.items[0]?.id??null);setAdvance(false);}},[advance,data,section]);
  const changeSection = (next: Section) => { setAdvance(false);setFeedback(''); setSection(next); setSelectedException(null); setFailure('all'); setQuery(''); setSearch(''); setPage(1); setData(null); setLoading(true); setRefresh(x => x + 1); };
  const signOut = async () => {
    setSigningOut(true);
    try { await logout(); onLogout(); }
    catch { setError('Utloggningen misslyckades. Försök igen.'); setSigningOut(false); }
  };
  return <div className="taxora-admin">
    <header className="taxora-admin-header">{brand}<span>{role === 'superadmin' ? 'Superadmin' : 'Support'} · Förhandsversion</span><button type="button" disabled={signingOut} onClick={signOut}>Logga ut</button></header>
    <div className="taxora-admin-layout">
      {!denied && <nav aria-label="Adminnavigation">{sections.filter(item => role === 'superadmin' || item.key === 'exceptions').map(item => <button type="button" key={item.key} aria-current={section === item.key ? 'page' : undefined} onClick={() => changeSection(item.key)}>{item.label}</button>)}</nav>}
      <main>
        <div className="taxora-admin-heading"><div><p>Intern arbetsyta · Staging</p><h1>{denied ? 'Åtkomst nekad' : sections.find(item => item.key === section)?.label}</h1></div><button type="button" disabled={loading} onClick={() => {setSelectedException(null);setRefresh(x => x + 1);}}>Uppdatera</button></div>
        {feedback && <p className="support-feedback" role="status">{feedback}</p>}
        {error && <p role="alert" className="taxora-admin-error">{error}</p>}
        {loading && <p role="status">Hämtar uppgifter…</p>}
        {!denied && !loading && !error && section === 'overview' && overview && <div className="taxora-admin-stats">
          {([{ key: 'organizations', label: 'Registrerade företag', value: overview.organizations }, { key: 'agencies', label: 'Redovisningsbyråer', value: overview.agencies }, { key: 'exceptions', label: 'Misslyckade dokument', value: overview.failedDocuments }] as const).map(item => <button type="button" key={item.key} onClick={() => changeSection(item.key)}><span>{item.label}</span><strong>{item.value.toLocaleString('sv-SE')}</strong></button>)}
          <div><span>Aktiva dokument (alla perioder)</span><strong>{overview.documents.toLocaleString('sv-SE')}</strong></div>
        </div>}
        {!denied && section !== 'overview' && section !== 'corrections' && !selectedException && <form className="taxora-admin-search" onSubmit={event => { event.preventDefault(); setPage(1); setQuery(search.trim()); }}><label>{section==='documents'?'Sök företag, leverantör eller fil':'Sök på namn'}<input value={search} maxLength={100} onChange={event => setSearch(event.target.value)} /></label>{section === 'exceptions' && <label>Feltyp<select value={failure} onChange={e=>{setPage(1);setFailure(e.target.value);}}><option value="all">Alla fel</option><option value="analysis">Dokumenttolkning</option><option value="posting">Konteringsförslag</option></select></label>}{section === "documents" && <label>Status<select value={failure} onChange={e=>{setPage(1);setFailure(e.target.value);}}><option value="all">Alla aktiva</option><option value="needs_review">Ej granskade</option><option value="reviewed">Granskade</option><option value="failed">Tekniska fel</option><option value="processing">Bearbetas</option></select></label>}<button type="submit">Sök</button></form>}
        {!denied && !loading && !error && section === 'documents' && (selectedException ? <AdminDocumentDetail key={selectedException} id={selectedException} onBack={()=>{setSelectedException(null);setRefresh(x=>x+1);}}/> : <p>Alla aktiva underlag, även när AI-tolkningen har lyckats men bokföringsuppgifter behöver kontrolleras.</p>)}
        {!denied && !loading && !error && section === 'exceptions' && (selectedException
          ? <AdminExceptionDetail key={selectedException} id={selectedException} canCorrect={role==='superadmin'} onBack={()=>setSelectedException(null)} onCorrected={message=>{setFeedback(message);setSelectedException(null);setPage(1);setAdvance(true);setRefresh(x=>x+1);}}
              onPrevious={data && data.items.findIndex(x=>x.id===selectedException)>0 ? ()=>setSelectedException(data.items[data.items.findIndex(x=>x.id===selectedException)-1].id) : undefined}
              onNext={data && data.items.findIndex(x=>x.id===selectedException)>=0 && data.items.findIndex(x=>x.id===selectedException)<data.items.length-1 ? ()=>setSelectedException(data.items[data.items.findIndex(x=>x.id===selectedException)+1].id) : undefined}/>
          : <p>Verkliga avvikelser i dokumenttolkning och konteringsförslag. Öppna ett ärende för att kontrollera originalet. Endast ej granskade, ej konterade dokument.</p>)}
        {!denied && !loading && !error && section !== 'overview' && section !== 'corrections' && !selectedException && data && <section className="taxora-admin-panel">
          <p>{data.total.toLocaleString('sv-SE')} poster</p>
          {data.items.length === 0 ? <p>Inga poster att visa.</p> : <div className="taxora-admin-scroll"><table><thead><tr>{(section === 'documents' ? ['Företag','Underlag','Period','Diagnostik','Uppladdat'] : section === 'exceptions' ? ['Företag', 'Dokument-ID / typ', 'Period', 'Avvikelse', 'Uppladdat'] : ['Namn', 'Status', 'Medlemmar', section === 'agencies' ? 'Aktiva kunder' : 'Dokument', 'Registrerat']).map(label => <th key={label} scope="col">{label}</th>)}</tr></thead><tbody>
            {data.items.map(item => section === 'documents' ? <tr key={item.id}><td>{item.organization}</td><td><button type="button" onClick={()=>setSelectedException(item.id)}>{item.supplier || item.fileName || item.kind}</button><small>{item.fileName}</small></td><td>{item.period?.slice(0,7)??'Okänd'}</td><td>{item.issues?.length?item.issues.map(diagnosticLabel).join(' · '):'Inga diagnostiska varningar'}<small>{item.analysisState} · {item.status}</small></td><td>{formatDate(item.createdAt)}</td></tr> : section === 'exceptions' ? <tr key={item.id}><td>{item.organization}</td><td><button type="button" onClick={()=>setSelectedException(item.id)}>Öppna {item.fileName ?? item.kind}</button><small>{item.id}</small></td><td>{item.period?.slice(0, 7) ?? 'Okänd'}</td><td>{[item.analysisState === 'failed' ? 'Dokumenttolkning' : '', item.postingHintState === 'failed' ? 'Konteringsförslag' : ''].filter(Boolean).join(' / ')}</td><td>{formatDate(item.createdAt)}</td></tr> : <tr key={item.id}><td>{item.name}</td><td>{statuses[item.status ?? ''] ?? item.status}</td><td>{item.members}</td><td>{section === 'agencies' ? item.clients : item.documents}</td><td>{formatDate(item.createdAt)}</td></tr>)}
          </tbody></table></div>}
          <div className="taxora-admin-pagination"><button type="button" disabled={page <= 1} onClick={() => setPage(p => p - 1)}>Föregående</button><span>Sida {page} av {Math.max(1, Math.ceil(data.total / 50))}</span><button type="button" disabled={page * 50 >= data.total} onClick={() => setPage(p => p + 1)}>Nästa</button></div>
        </section>}
        {!denied&&!loading&&!error&&section==='corrections'&&history&&<><CorrectionHistory items={history.items}/><div className="taxora-admin-pagination"><button type="button" disabled={page<=1} onClick={()=>setPage(p=>p-1)}>Föregående</button><span>Sida {page} av {Math.max(1,Math.ceil(history.total/50))}</span><button type="button" disabled={page*50>=history.total} onClick={()=>setPage(p=>p+1)}>Nästa</button></div></>}
      </main>
    </div>
  </div>;
}
