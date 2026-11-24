import { useEffect, useState } from 'react';
import { kindLabels, monthLabel } from './AccountingDocuments';
import type { DocumentKind } from './AccountingDocuments';

type Doc = { id: string; fileName: string; kind: DocumentKind; period: string | null; documentDate: string | null; supplier: string | null; grossAmount: number | null; vatAmount: number | null; currency: string | null; status: string; analysisState: string; revision: string; reviewedAt: string | null };
type Review = { kind: DocumentKind; supplier: string; documentDate: string; month: string; currency: string; grossAmount: string; vatAmount: string };
const pending = (d: Doc) => ['queued','processing'].includes(d.analysisState);
const complete = (d: Doc) => !!d.period && !!d.documentDate && !!d.supplier && !!d.currency && d.grossAmount != null && d.vatAmount != null;
const label = (d: Doc) => d.status === 'reviewed' ? 'Granskat' : pending(d) ? 'Analyseras' : complete(d) ? 'Ej granskat' : 'Behöver kompletteras';
const money = (value: number | null, currency: string | null) => value == null ? '–' : value.toLocaleString('sv-SE', {minimumFractionDigits: 2, maximumFractionDigits: 2}) + ' ' + (currency ?? '');
const canReview = (d: Doc) => d.status === 'needs_review' && !pending(d);
const initial = (d: Doc): Review => ({ kind:d.kind, supplier:d.supplier??'', documentDate:d.documentDate??'', month:d.period?.slice(0,7)??'', currency:d.currency??'', grossAmount:d.grossAmount==null?'':String(d.grossAmount), vatAmount:d.vatAmount==null?'':String(d.vatAmount) });
async function checked(response: Response) {
  if (response.ok) return response.json();
  const body = await response.json().catch(() => ({}));
  throw new Error(body.message || 'Kunde inte hantera underlaget (' + response.status + ').');
}
export function AgencyDocuments({ organizationId }: { organizationId: string }) {
  const base = '/api/agencies/organizations/' + encodeURIComponent(organizationId) + '/documents';
  const [docs, setDocs] = useState<Doc[]>([]);
  const [period, setPeriod] = useState('');
  const [unassigned, setUnassigned] = useState(false);
  const [filter, setFilter] = useState('');
  const [page, setPage] = useState(0);
  const [reload, setReload] = useState(0);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');
  const [selected, setSelected] = useState<Doc | null>(null);
  const [form, setForm] = useState<Review | null>(null);
  const [confirmed, setConfirmed] = useState(false);
  useEffect(() => {
    let live = true;
    const abort = new AbortController();
    setLoading(true); setError(''); setDocs([]); setSelected(null); setForm(null); setConfirmed(false);
    const params = new URLSearchParams({page:String(page), month:unassigned?'unassigned':period, status:filter});
    fetch(base + '?' + params, { credentials: 'include', cache: 'no-store', signal: abort.signal }).then(checked)
      .then(rows => { if (live) setDocs(rows as Doc[]); })
      .catch(e => { if (live) setError(e instanceof Error ? e.message : 'Kunde inte läsa dokument.'); })
      .finally(() => { if (live) setLoading(false); });
    return () => { live = false; abort.abort(); };
  }, [base,page,reload,period,unassigned,filter]);
  const review = async () => {
    if (!selected || !form || !confirmed || busy) return;
    const gross = Number(form.grossAmount.replace(',','.'));
    const vat = Number(form.vatAmount.replace(',','.'));
    if (!form.grossAmount.trim() || !form.vatAmount.trim() || !Number.isFinite(gross) || !Number.isFinite(vat)) {
      setError('Ange totalbelopp och moms från originalet.'); return;
    }
    setBusy(true); setError(''); setNotice('');
    try {
      const { token } = await checked(await fetch('/api/auth/csrf', { credentials:'include', cache:'no-store' }));
      await checked(await fetch(base + '/' + encodeURIComponent(selected.id) + '/review', { method:'POST', credentials:'include',
        headers:{ 'Content-Type':'application/json', 'X-Taxora-CSRF':token }, body:JSON.stringify({ ...form, grossAmount:gross, vatAmount:vat, revision:selected.revision, confirmed:true }) }));
      setNotice('Underlaget har granskats. Det är inte bokfört.');
      setReload(v => v + 1);
    } catch(e) { setError(e instanceof Error ? e.message : 'Granskningen misslyckades.'); }
    finally { setBusy(false); }
  };
  const change = (key: keyof Review, value: string) => { setConfirmed(false); setForm(old => old ? { ...old, [key]:value } : old); };
  const open = (d:Doc) => { setSelected(d); setForm(initial(d)); setConfirmed(false); setError(''); setNotice(''); };
  return <section className="agency-document-panel" aria-label="Kvitton och fakturor">
    <div className="agency-portal-section-heading"><div><h3>Kvitton och fakturor</h3><p>Underlagen delas automatiskt via kundens aktiva byråkoppling.</p></div>
      <button type="button" className="portal-minor-action agency-small" disabled={busy || loading} onClick={() => setReload(v => v+1)}>Uppdatera</button></div>
    {error && <p role="alert" className="portal-feedback portal-feedback-error">{error}</p>}
    {notice && <p role="status" className="portal-feedback">{notice}</p>}
    <div className="agency-document-filters">
      <label>Månad<input type="month" value={period} disabled={busy || unassigned} onChange={e=>{setPeriod(e.target.value);setPage(0);}}/></label>
      <label className="agency-inline-check"><input type="checkbox" checked={unassigned} disabled={busy} onChange={e=>{setUnassigned(e.target.checked);setPage(0);}}/> Utan månad</label>
      <label>Granskning<select value={filter} disabled={busy} onChange={e=>{setFilter(e.target.value);setPage(0);}}><option value="">Alla</option><option value="pending">Inte granskade</option><option value="reviewed">Granskade</option></select></label>
      <button type="button" disabled={busy} className="portal-minor-action agency-small" onClick={()=>{setPeriod('');setUnassigned(false);setFilter('');setPage(0);}}>Rensa filter</button>
    </div>
    {loading ? <p role="status">Hämtar underlag …</p> : !docs.length ? <p>Inga underlag i detta urval.</p> : <div className="agency-table-wrap"><table className="agency-table">
      <thead><tr><th>Underlag</th><th>Månad / datum</th><th>Belopp inkl. moms</th><th>Moms</th><th>Status</th><th>Åtgärd</th></tr></thead>
      <tbody>{docs.map(d=><tr key={d.id}><td><strong>{d.supplier || d.fileName}</strong><span className="agency-client-contact">{kindLabels[d.kind]} · {d.fileName}</span></td>
        <td>{d.period ? monthLabel(d.period.slice(0,7)) : 'Utan månad'}<span className="agency-client-contact">{d.documentDate ?? 'Datum saknas'}</span></td>
        <td>{money(d.grossAmount,d.currency)}</td><td>{money(d.vatAmount,d.currency)}</td><td>{label(d)}</td>
        <td><div className="agency-row-actions"><a href={base+'/'+encodeURIComponent(d.id)+'/original'} download>Ladda ned original</a>
          {canReview(d) && <button type="button" disabled={busy} className="portal-minor-action agency-small" onClick={()=>open(d)}>{complete(d)?'Granska':'Komplettera'}</button>}</div></td></tr>)}</tbody></table></div>}
    {selected && form && <form className="agency-review-form" onSubmit={e=>{e.preventDefault();void review();}}>
      <div className="agency-portal-section-heading"><div><h3>Granska underlag</h3><p>{selected.fileName}</p></div><button type="button" className="portal-minor-action agency-small" disabled={busy} onClick={()=>{setSelected(null);setForm(null);}}>Stäng</button></div>
      <p>Jämför med originalet. Rätta endast det som inte stämmer. Originalfilen förändras inte.</p>
      <a href={base+'/'+encodeURIComponent(selected.id)+'/original'} download>Ladda ned original för kontroll</a>
      <fieldset disabled={busy} className="agency-review-fields">
        <label>Leverantör<input required maxLength={250} value={form.supplier} onChange={e=>change('supplier',e.target.value)}/></label>
        <label>Dokumenttyp<select value={form.kind} onChange={e=>change('kind',e.target.value)}>{Object.entries(kindLabels).map(([k,v])=><option key={k} value={k}>{v}</option>)}</select></label>
        <label>Dokumentdatum<input required type="date" value={form.documentDate} onChange={e=>{const value=e.target.value;setConfirmed(false);setForm(old=>old?{...old,documentDate:value,month:(!old.month||old.month===old.documentDate.slice(0,7))?value.slice(0,7):old.month}:old);}}/></label>
        <label>Underlagsmånad<input required type="month" value={form.month} onChange={e=>change('month',e.target.value)}/></label>
        <label>Totalt inkl. moms<input required inputMode="decimal" value={form.grossAmount} onChange={e=>change('grossAmount',e.target.value)}/></label>
        <label>Moms enligt original<input required inputMode="decimal" value={form.vatAmount} onChange={e=>change('vatAmount',e.target.value)}/></label>
        <label>Valuta (ISO-kod)<input required minLength={3} maxLength={3} value={form.currency} onChange={e=>change('currency',e.target.value.toUpperCase())}/></label>
      </fieldset>
      <label className="agency-inline-check"><input type="checkbox" checked={confirmed} disabled={busy} onChange={e=>setConfirmed(e.target.checked)}/> Jag har kontrollerat uppgifterna mot originalet.</label>
      <p>Granskning låser underlaget mot vanliga kundändringar. Det innebär inte att underlaget är bokfört.</p>
      {error && <p role="alert" className="portal-feedback portal-feedback-error">{error}</p>}
      <button type="submit" className="agency-primary" disabled={busy||!confirmed}>{busy?'Sparar …':'Godkänn granskning'}</button>
    </form>}
    <div className="agency-row-actions"><button type="button" disabled={busy||loading||page===0} onClick={()=>setPage(v=>v-1)}>Föregående</button><span>Sida {page+1}</span><button type="button" disabled={busy||loading||docs.length<100} onClick={()=>setPage(v=>v+1)}>Nästa</button></div>
    <p className="agency-portal-empty">Granskning av underlag innebär inte att en verifikation har bokförts eller exporterats.</p>
  </section>;
}
