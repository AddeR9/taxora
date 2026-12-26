import { useState } from 'react';
import '@/features/documents/accountingDocuments.css';

export type BookingView = { state: 'booked' | 'awaiting_payment'; number?: number | null; year?: number | null };

const today = () => new Intl.DateTimeFormat('sv-SE', { timeZone: 'Europe/Stockholm' }).format(new Date());
const sources: [string, string][] = [['business', 'Företagets konto eller kort'], ['private', 'Privat, egna pengar'], ['cash', 'Kontant']];

// Cash method: a completed document is booked when the customer confirms it is paid. No bank match needed.
export function PaymentConfirmationCard({ id, revision, kind, documentDate, booking, endpoint, onChanged }:
  { id: string; revision: string; kind: string; documentDate?: string | null; booking: BookingView; endpoint: string; onChanged: (message: string) => void }) {
  const [open, setOpen] = useState(false);
  const [date, setDate] = useState(kind === 'receipt' && documentDate ? documentDate : today());
  const [from, setFrom] = useState('business');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  if (booking.state === 'booked')
    return <p className="taxora-booking is-booked">Bokförd · verifikation {booking.number}</p>;
  async function confirm() {
    if (busy || !date) return;
    setBusy(true); setError('');
    try {
      const csrf = await fetch('/api/auth/csrf', { credentials: 'include', cache: 'no-store' });
      if (!csrf.ok) throw new Error('Sessionen behöver förnyas. Ladda om sidan.');
      const { token } = await csrf.json();
      const r = await fetch(endpoint, { method: 'POST', credentials: 'include', cache: 'no-store',
        headers: { 'Content-Type': 'application/json', 'X-Taxora-CSRF': token },
        body: JSON.stringify({ revision, paymentDate: date, paidFrom: from, confirmed: true }) });
      const body = await r.json().catch(() => ({}));
      if (!r.ok) throw new Error(body.message ?? 'Det gick inte att spara. Försök igen.');
      setOpen(false); onChanged(body.message);
    } catch (e) { setError(e instanceof Error ? e.message : 'Det gick inte att spara.'); }
    finally { setBusy(false); }
  }
  return <div className="taxora-booking is-waiting" data-document={id}>
    <p><strong>Väntar på betalning.</strong> Bokförs när du bekräftar att den är betald.</p>
    {!open ? <button type="button" className="taxora-doc-link" onClick={() => setOpen(true)}>Den är betald</button>
      : <form className="taxora-doc-edit" onSubmit={e => { e.preventDefault(); void confirm(); }}>
        <label>Betaldatum<input type="date" required value={date} max={today()} disabled={busy} onChange={e => setDate(e.target.value)}/></label>
        <fieldset disabled={busy}><legend>Betalt från</legend>{sources.map(([v, l]) =>
          <label key={v}><input type="radio" name={'paid-from-' + id} checked={from === v} onChange={() => setFrom(v)}/> {l}</label>)}</fieldset>
        {error && <p role="alert">{error}</p>}
        <button type="submit" disabled={busy || !date}>{busy ? 'Sparar…' : 'Bekräfta betalning'}</button>
        <button type="button" className="taxora-doc-link" disabled={busy} onClick={() => setOpen(false)}>Avbryt</button>
      </form>}
  </div>;
}
