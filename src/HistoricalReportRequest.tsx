import { useMemo, useState } from 'react';
import { requestHistoricalMonth } from './reportSyncApi';
import { usePortalLanguage } from './portalI18n';
import type { PortalLanguage } from './portalI18n';

export function selectableMonths(now: Date = new Date(), language: PortalLanguage = 'sv'): { value: string; label: string }[] {
  const parts = new Intl.DateTimeFormat('en-GB', {
    timeZone: 'Europe/Stockholm', year: 'numeric', month: '2-digit'
  }).formatToParts(now);
  const year = Number(parts.find(part => part.type === 'year')?.value);
  const month = Number(parts.find(part => part.type === 'month')?.value);
  const formatter = new Intl.DateTimeFormat(language === 'sv' ? 'sv-SE' : 'en-GB', {
    month: 'long', year: 'numeric', timeZone: 'UTC'
  });
  return Array.from({ length: 12 }, (_, index) => {
    const date = new Date(Date.UTC(year, month - 2 - index, 1));
    const value = `${date.getUTCFullYear()}-${String(date.getUTCMonth() + 1).padStart(2, '0')}`;
    const label = formatter.format(date);
    return { value, label: label[0].toUpperCase() + label.slice(1) };
  });
}

export function HistoricalReportRequest({ onQueued, canRequest }: { onQueued: () => Promise<void>; canRequest: boolean }) {
  const { language, t } = usePortalLanguage();
  const months = useMemo(() => selectableMonths(new Date(), language), [language]);
  const [selected, setSelected] = useState(months[0]?.value ?? '');
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState('');
  const [error, setError] = useState('');

  const queue = async (event: React.FormEvent) => {
    event.preventDefault();
    if (!selected || busy || !canRequest) return;
    setBusy(true); setNotice(''); setError('');
    try {
      const result = await requestHistoricalMonth(selected);
      setNotice(result.status === 'reauth_required' ? 'history.reauth' : result.status === 'awaiting_connection' ? 'history.waiting' : result.status === 'running' ? 'history.running' : 'history.queued');
      await onQueued();
    } catch (err) {
      setError(language === 'en' ? t('history.error') : err instanceof Error ? err.message : t('history.error'));
    } finally { setBusy(false); }
  };

  return <form className="taxora-historical-request" onSubmit={event => { void queue(event); }}>
    <div className="taxora-request-heading">
      <strong>{t('history.title')}</strong>
      <p>{t('history.description')}</p>
    </div>
    <div className="taxora-request-controls">
      <label className="taxora-request-label" htmlFor="taxora-request-month">{t('history.month')}</label>
      <select id="taxora-request-month" value={selected} disabled={busy}
        onChange={event => setSelected(event.target.value)}>
        {months.map(month => <option value={month.value} key={month.value}>{month.label}</option>)}
      </select>
      <button className="taxora-request-button" type="submit" disabled={busy || !selected || !canRequest}>
        {busy ? t('history.saving') : t('history.request')}
      </button>
    </div>
    {!canRequest && <p className="taxora-request-auth-note" role="note">{t("history.connectFirst")}</p>}
    {notice && <p className="taxora-request-notice" role="status">{t(notice)}</p>}
    {error && <p className="taxora-request-error" role="alert">{error}</p>}
    <p className="taxora-request-footnote">
      {t('history.note')}
    </p>
  </form>;
}
