import { useEffect, useState } from 'react';
import { kindLabels, monthLabel } from './AccountingDocuments';
import type { DocumentKind } from './AccountingDocuments';

type Doc = { id: string; fileName: string; kind: DocumentKind; period: string | null; documentDate: string | null; supplier: string | null; grossAmount: number | null; vatAmount: number | null; currency: string | null; status: string; analysisState: string; revision: string; reviewedAt: string | null };
const label = (d: Doc) => d.status === 'reviewed' ? 'Granskat' : d.analysisState === 'queued' || d.analysisState === 'processing' ? 'Analyseras' : d.period ? 'Ej granskat' : 'Behöver kompletteras';
const money = (value: number | null, currency: string | null) => value == null ? '–' : value.toLocaleString('sv-SE', {minimumFractionDigits: 2, maximumFractionDigits: 2}) + ' ' + (currency ?? '');
const canReview = (d: Doc) => d.status === 'needs_review' && !!d.period && ['sorted','manual'].includes(d.analysisState) && !!d.documentDate && !!d.supplier && !!d.currency && d.grossAmount != null && d.vatAmount != null;
async function checked(response: Response) {
  if (response.ok) return response.json();
  const body = await response.json().catch(() => ({}));
  throw new Error(body.message || 'Kunde inte hantera underlaget (' + response.status + ').');
}
export function AgencyDocuments({ organizationId }: { organizationId: string }) {
  const base = '/api/agencies/organizations/' + encodeURIComponent(organizationId) + '/documents';
  const [docs, setDocs] = useState<Doc[]>([]);
  const [period, setPeriod] = useState('all');
  const [filter, setFilter] = useState('all');
  const [page, setPage] = useState(0);
  const [reload, setReload] = useState(0);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');
  const [confirm, setConfirm] = useState<string | null>(null);
  useEffect(() => {
    let live = true;
    const abort = new AbortController();
    setLoading(true); setError(''); setDocs([]); setConfirm(null);
    fetch(base + '?page=' + page, { credentials: 'include', cache: 'no-store', signal: abort.signal }).then(checked)
      .then(rows => { if (live) setDocs(rows as Doc[]); })
      .catch(e => { if (live) setError(e instanceof Error ? e.message : 'Kunde inte läsa dokument.'); })
      .finally(() => { if (live) setLoading(false); });
    return () => { live = false; abort.abort(); };
  }, [base,page,reload]);
  const review = async (doc: Doc) => {
    setBusy(true); setError(''); setNotice('');
    try {
      const { token } = await checked(await fetch('/api/auth/csrf', { credentials:'include', cache:'no-store' }));
      await checked(await fetch(base + '/' + encodeURIComponent(doc.id) + '/review', { method:'POST', credentials:'include',
        headers:{ 'Content-Type':'application/json', 'X-Taxora-CSRF':token }, body:JSON.stringify({ revision:doc.revision, confirmed:true }) }));
      setNotice('Underlaget har granskats. Det är inte bokfört.');
      setReload(v => v + 1);
    } catch(e) { setError(e instanceof Error ? e.message : 'Granskningen misslyckades.'); }
    finally { setBusy(false); setConfirm(null); }
  };
  const periods = [...new Set(docs.map(d => d.period?.slice(0,7) ?? 'unassigned'))];
  const shown = docs.filter(d => (period === 'all' || (d.period?.slice(0,7) ?? 'unassigned') === period) &&
    (filter === 'all' || (filter === 'reviewed' ? d.status === 'reviewed' : d.status !== 'reviewed')));
  return <section className="agency-document-panel" aria-label="Kvitton och fakturor">
    <div className="agency-portal-section-heading"><div><h3>Kvitton och fakturor</h3><p>Underlagen delas automatiskt via kundens aktiva byråkoppling.</p></div>
      <button type="button" className="portal-minor-action agency-small" disabled={busy || loading} onClick={() => setReload(v => v+1)}>Uppdatera</button></div>
    {error && <p role="alert" className="portal-feedback portal-feedback-error">{error}</p>}
    {notice && <p role="status" className="portal-feedback">{notice}</p>}
    <div className="agency-document-filters">
      <label>Månad<select value={period} onChange={e=>setPeriod(e.target.value)}><option value="all">Alla månader på sidan</option>{periods.map(m=><option key={m} value={m}>{m==='unassigned'?'Utan månad':monthLabel(m)}</option>)}</select></label>
      <label>Granskning<select value={filter} onChange={e=>setFilter(e.target.value)}><option value="all">Alla</option><option value="pending">Inte granskade</option><option value="reviewed">Granskade</option></select></label>
    </div>
    {loading ? <p role="status">Hämtar underlag …</p> : !shown.length ? <p>Inga underlag i detta urval.</p> : <div className="agency-table-wrap"><table className="agency-table">
      <thead><tr><th>Underlag</th><th>Månad / datum</th><th>Belopp inkl. moms</th><th>Moms</th><th>Status</th><th>Åtgärd</th></tr></thead>
      <tbody>{shown.map(d=><tr key={d.id}><td><strong>{d.supplier || d.fileName}</strong><span className="agency-client-contact">{kindLabels[d.kind]} · {d.fileName}</span></td>
        <td>{d.period ? monthLabel(d.period.slice(0,7)) : 'Utan månad'}<span className="agency-client-contact">{d.documentDate ?? 'Datum saknas'}</span></td>
        <td>{money(d.grossAmount,d.currency)}</td><td>{money(d.vatAmount,d.currency)}</td><td>{label(d)}</td>
        <td><div className="agency-row-actions"><a href={base+'/'+encodeURIComponent(d.id)+'/original'} download>Ladda ned original</a>
          {canReview(d) && <button type="button" disabled={busy} className="portal-minor-action agency-small" onClick={()=>setConfirm(d.id)}>Granska</button>}</div>
          {confirm === d.id && <div className="agency-document-confirm"><p>Bekräfta att originalet har kontrollerats mot datum, typ, leverantör, belopp, valuta och moms. Underlaget låses för kundens vanliga ändringar. Detta är inte bokföring.</p><button type="button" className="agency-primary agency-small" disabled={busy} onClick={()=>void review(d)}>Godkänn granskning</button> <button type="button" disabled={busy} onClick={()=>setConfirm(null)}>Avbryt</button></div>}
          {!canReview(d) && d.status !== 'reviewed' && !['queued','processing'].includes(d.analysisState) && <small>Komplettering krävs före godkännande.</small>}
        </td></tr>)}</tbody></table></div>}
    <div className="agency-row-actions"><button type="button" disabled={busy||loading||page===0} onClick={()=>{setPeriod('all');setPage(v=>v-1);}}>Föregående</button><span>Sida {page+1}</span><button type="button" disabled={busy||loading||docs.length<100} onClick={()=>{setPeriod('all');setPage(v=>v+1);}}>Nästa</button></div>
    <p className="agency-portal-empty">Granskning av underlag innebär inte att en verifikation har bokförts eller exporterats.</p>
  </section>;
}
