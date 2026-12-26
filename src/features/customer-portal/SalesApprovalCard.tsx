import { useEffect, useState } from 'react';
import { formatDocumentAmount } from '@/features/documents/costSummary';
import '@/features/documents/accountingDocuments.css';

type Sales = { state: string; revision: string | null; sourceDocumentId: string | null; gross: number | null; vat: number | null;
  manualUpload: boolean; monthEnded: boolean; booking: number | null; byAgency: boolean; canApprove: boolean };

// The customer confirms the month's app sales; approval books them at once on the last day of the month.
export function SalesApprovalCard({ reportId, refreshKey }: { reportId: string; refreshKey?: string }) {
  const url = '/api/account/reports/' + encodeURIComponent(reportId) + '/sales';
  const [sales, setSales] = useState<Sales | null>(null);
  const [manual, setManual] = useState(false);
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState('');
  const [error, setError] = useState('');
  const [reload, setReload] = useState(0);
  useEffect(() => {
    const controller = new AbortController();
    fetch(url, { credentials: 'include', cache: 'no-store', signal: controller.signal })
      .then(r => r.ok ? r.json() as Promise<Sales> : null).then(s => { if (!controller.signal.aborted) setSales(s); })
      .catch(() => { if (!controller.signal.aborted) setSales(null); });
    return () => controller.abort();
  }, [url, refreshKey, reload]);
  if (!sales) return null;
  async function approve() {
    if (!sales || busy) return;
    setBusy(true); setError(''); setMessage('');
    try {
      const csrf = await fetch('/api/auth/csrf', { credentials: 'include', cache: 'no-store' });
      if (!csrf.ok) throw new Error('Sessionen behöver förnyas. Ladda om sidan.');
      const { token } = await csrf.json();
      const r = await fetch(url, { method: 'POST', credentials: 'include', cache: 'no-store',
        headers: { 'Content-Type': 'application/json', 'X-Taxora-CSRF': token },
        body: JSON.stringify({ revision: sales.revision, sourceDocumentId: sales.sourceDocumentId, confirmed: true, manualSourceConfirmed: manual }) });
      const body = await r.json().catch(() => ({}));
      if (!r.ok) throw new Error(body.message ?? 'Det gick inte att godkänna. Försök igen.');
      setMessage(body.message); setReload(n => n + 1);
    } catch (e) { setError(e instanceof Error ? e.message : 'Det gick inte att godkänna.'); }
    finally { setBusy(false); }
  }
  if (sales.booking) return <p className="taxora-booking is-booked">Försäljningen är bokförd · verifikation {sales.booking}</p>;
  if (sales.state === 'approved') return <p className="taxora-booking">Försäljningen är godkänd.</p>;
  if (sales.state !== 'ready') return null;
  if (sales.byAgency) return <p className="taxora-booking">Din redovisningsbyrå godkänner månadens försäljning.</p>;
  if (!sales.monthEnded) return <p className="taxora-booking">Du godkänner försäljningen när månaden är slut.</p>;
  return <div className="taxora-booking is-waiting">
    <p><strong>Stämmer försäljningen?</strong> {sales.gross != null && formatDocumentAmount(sales.gross, 'SEK')} inkl. moms
      {sales.vat != null && <> (moms {formatDocumentAmount(sales.vat, 'SEK')})</>}. När du godkänner bokförs den.</p>
    {sales.manualUpload && <label><input type="checkbox" checked={manual} disabled={busy} onChange={e => setManual(e.target.checked)}/> Rapporten gäller mitt företag och hela månaden</label>}
    {error && <p role="alert">{error}</p>}
    {message && <p role="status">{message}</p>}
    {sales.canApprove && <button type="button" className="taxora-doc-primary" disabled={busy || (sales.manualUpload && !manual)} onClick={() => void approve()}>
      {busy ? 'Bokför…' : 'Godkänn och bokför'}</button>}
  </div>;
}
