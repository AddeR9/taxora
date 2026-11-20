import { useMemo, useState } from 'react';
import { requestHistoricalMonth } from './reportSyncApi';

export function selectableMonths(now: Date = new Date()): { value: string; label: string }[] {
  const parts = new Intl.DateTimeFormat('en-GB', {
    timeZone: 'Europe/Stockholm', year: 'numeric', month: '2-digit'
  }).formatToParts(now);
  const year = Number(parts.find(part => part.type === 'year')?.value);
  const month = Number(parts.find(part => part.type === 'month')?.value);
  const formatter = new Intl.DateTimeFormat('sv-SE', {
    month: 'long', year: 'numeric', timeZone: 'UTC'
  });
  return Array.from({ length: 12 }, (_, index) => {
    const date = new Date(Date.UTC(year, month - 2 - index, 1));
    const value = `${date.getUTCFullYear()}-${String(date.getUTCMonth() + 1).padStart(2, '0')}`;
    const label = formatter.format(date);
    return { value, label: label[0].toUpperCase() + label.slice(1) };
  });
}

export function HistoricalReportRequest({ onQueued }: { onQueued: () => Promise<void> }) {
  const months = useMemo(() => selectableMonths(), []);
  const [selected, setSelected] = useState(months[0]?.value ?? '');
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState('');
  const [error, setError] = useState('');

  const queue = async (event: React.FormEvent) => {
    event.preventDefault();
    if (!selected || busy) return;
    setBusy(true); setNotice(''); setError('');
    try {
      const result = await requestHistoricalMonth(selected);
      setNotice(result.message);
      await onQueued();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Begäran misslyckades.');
    } finally { setBusy(false); }
  };

  return <form className="taxora-historical-request" onSubmit={event => { void queue(event); }}>
    <div className="taxora-request-heading">
      <strong>Hämta Åkarnet-underlag</strong>
      <p>Välj bland de senaste 12 avslutade månaderna. En misslyckad begäran ligger kvar tills den kan hanteras.</p>
    </div>
    <div className="taxora-request-controls">
      <label className="taxora-request-label" htmlFor="taxora-request-month">Månad</label>
      <select id="taxora-request-month" value={selected} disabled={busy}
        onChange={event => setSelected(event.target.value)}>
        {months.map(month => <option value={month.value} key={month.value}>{month.label}</option>)}
      </select>
      <button className="taxora-request-button" type="submit" disabled={busy || !selected}>
        {busy ? 'Sparar …' : 'Begär Åkarnet-underlag'}
      </button>
    </div>
    {notice && <p className="taxora-request-notice" role="status">{notice}</p>}
    {error && <p className="taxora-request-error" role="alert">{error}</p>}
    <p className="taxora-request-footnote">
      Begäran sparas i Taxora. Själva Åkarnet-hämtningen kräver en ansluten serverconnector;
      ingen export påbörjas enbart av den här knappen i prototypen.
    </p>
  </form>;
}
