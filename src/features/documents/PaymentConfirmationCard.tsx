import { useState } from 'react';
import { TaxoraIcon, type TaxoraIconName } from '@/shared/ui/TaxoraIcon';
import '@/features/documents/accountingDocuments.css';

export type BookingView = { state: 'booked' | 'awaiting_payment'; number?: number | null; year?: number | null };

const today = () => new Intl.DateTimeFormat('sv-SE', { timeZone: 'Europe/Stockholm' }).format(new Date());
const sources: [string, string, TaxoraIconName][] = [
  ['business', 'Företagets konto eller kort', 'card'],
  ['private', 'Privata pengar', 'person'],
  ['cash', 'Kontant', 'finance'],
];

// Cash method: a completed document is booked when the customer confirms it is paid. No bank match needed.
export function PaymentConfirmationCard({ id, revision, kind, documentDate, booking, endpoint, onChanged }:
  { id: string; revision: string; kind: string; documentDate?: string | null; booking: BookingView; endpoint: string; onChanged: (message: string) => void }) {
  const [open, setOpen] = useState(false);
  const [date, setDate] = useState(kind === 'receipt' && documentDate ? documentDate : today());
  const [from, setFrom] = useState('business');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState('');
  if (booking.state === 'booked')
    return <p className="taxora-booking is-booked" role="status">
      <TaxoraIcon name="confirmed" size={17}/> Bokförd · verifikation {booking.number}
    </p>;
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
    {!open ? <div className="booking-summary">
      <span><TaxoraIcon name="clock"/> Väntar på betalning</span>
      <button type="button" className="booking-primary" onClick={() => setOpen(true)}>Den är betald</button>
    </div> : <form onSubmit={e => { e.preventDefault(); void confirm(); }}>
      <label className="booking-date">
        <TaxoraIcon name="calendar"/> Betaldatum
        <input type="date" required value={date} max={today()} disabled={busy} onChange={e => setDate(e.target.value)}/>
      </label>
      <fieldset disabled={busy}>
        <legend>Betalt från</legend>
        {sources.map(([v, label, icon]) =>
          <label key={v} className="booking-source">
            <TaxoraIcon name={icon}/>
            <span>{label}</span>
            <input type="radio" name={'paid-from-' + id} value={v} checked={from === v} onChange={() => setFrom(v)}/>
          </label>)}
      </fieldset>
      {error && <p role="alert">{error}</p>}
      <div className="booking-actions">
        <button type="submit" className="booking-primary" disabled={busy || !date}>{busy ? 'Sparar…' : 'Bekräfta betalning'}</button>
        <button type="button" className="taxora-doc-link" disabled={busy} onClick={() => {setError(''); setOpen(false);}}>Avbryt</button>
      </div>
    </form>}
  </div>;
}
