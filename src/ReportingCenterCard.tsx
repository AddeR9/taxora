import { useEffect, useState } from 'react';
import type { AkarnetState } from './connectionApi';
import { getReportingCenters, selectReportingCenter } from './accountHubApi';
import type { ReportingCenterProvider } from './accountHubApi';
import { usePortalLanguage } from './portalI18n';

function akarnetStatus(connection: AkarnetState | null, t: (key: string) => string) {
  if (connection?.connected) return { label: t('center.connected'), tone: 'success' };
  if (connection?.status === 'reauth_required') return { label: t('center.reauth'), tone: 'warning' };
  if (connection?.status === 'pending_auth') return { label: t('center.pending'), tone: 'warning' };
  return { label: t('center.disconnected'), tone: 'neutral' };
}

export function ReportingCenterCard({ connection }: { connection: AkarnetState | null }) {
  const { language, locale, t } = usePortalLanguage();
  const [providers, setProviders] = useState<ReportingCenterProvider[]>([]);
  const [selected, setSelected] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState('');

  useEffect(() => {
    let active = true;
    getReportingCenters().then(data => {
      if (!active) return;
      setProviders(data.providers);
      // A legacy Åkarnet connection is preserved and can be shown as the
      // primary source even if the account has no explicit preferred center.
      setSelected(data.selectedProviderId || (connection?.connectionId ? 'akarnet' : null));
    }).catch(err => {
      if (active) setError(language === 'en'
        ? t('center.loadingError')
        : err instanceof Error ? err.message : t('center.loadingError'));
    }).finally(() => { if (active) setLoading(false); });
    return () => { active = false; };
  }, []);

  const choose = async (providerId: string) => {
    if (saving || selected === providerId) return;
    setSaving(true); setError('');
    try {
      const result = await selectReportingCenter(providerId);
      // This only records the preferred center; no connection is created.
      setSelected(result.selectedProviderId);
    } catch (err) {
      setError(language === 'en'
        ? t('center.selectError')
        : err instanceof Error ? err.message : t('center.selectError'));
    } finally { setSaving(false); }
  };

  const current = providers.find(provider => provider.id === selected);
  const akarnet = akarnetStatus(connection, t);

  return <section className="portal-panel taxora-center-card" aria-labelledby="taxora-center-heading">
    <span className="portal-step">{t('center.step')}</span>
    <h2 id="taxora-center-heading">{t('center.title')}</h2>
    {loading ? <p className="portal-muted">{t('center.loading')}</p> : <>
      <fieldset className="taxora-center-options" disabled={saving}>
        <legend>{t('center.legend')}</legend>
        {providers.map(provider => {
          const status = provider.id === 'akarnet'
            ? akarnet : { label: t('center.coming'), tone: 'neutral' };
          return <label key={provider.id}
            className={`taxora-center-option${selected === provider.id ? ' is-selected' : ''}`}>
            <input type="radio" name="reporting-center" value={provider.id}
              checked={selected === provider.id}
              onChange={() => { void choose(provider.id); }}/>
            <span className="taxora-center-option-content">
              <strong>{provider.name}</strong>
              <small>{provider.id === 'akarnet' ? t('center.akarnetDescription') : t('center.unknown')}</small>
            </span>
            <span className={`taxora-chip taxora-chip-${status.tone}`}>{status.label}</span>
          </label>;
        })}
      </fieldset>

      {selected === 'akarnet' && <div className="taxora-center-auth">
        {connection?.connected ? <>
          <p className="taxora-center-help">{t('center.authenticated')}</p>
          {connection.lastExportedAt && <p className="portal-muted">{t('center.lastExport')} {new Date(connection.lastExportedAt).toLocaleDateString(locale)}</p>}
        </> : <>
          {connection?.status === 'pending_auth' &&
            <p className="taxora-center-help">{t('center.pendingLegacy')}</p>}
          <p className="taxora-center-help">{t('center.signInRequired')}</p>
          <button type="button" className="portal-minor-action taxora-center-connect-action"
            disabled aria-describedby="taxora-center-unavailable">
            {connection?.status === 'reauth_required' ? t('center.reconnect') : t('center.connect')}
          </button>
          <p id="taxora-center-unavailable" className="taxora-center-unavailable" role="note">
            {t('center.authUnavailable')}
          </p>
        </>}
      </div>}

      {current && selected !== 'akarnet' &&
        <p className="taxora-center-help">{t('center.plannedHelp')}</p>}
      {!selected && providers.length > 0 &&
        <p className="taxora-center-help">{t('center.choose')}</p>}
      <p className="taxora-center-footnote">{t('center.footnote')}</p>
    </>}
    {error && <p className="taxora-inline-error" role="alert">{error}</p>}
  </section>;
}
