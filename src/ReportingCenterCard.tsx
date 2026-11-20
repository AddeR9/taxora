import { useEffect, useState } from 'react';
import type { AkarnetState } from './connectionApi';
import { getReportingCenters, selectReportingCenter } from './accountHubApi';
import type { ReportingCenterProvider } from './accountHubApi';

function akarnetStatus(connection: AkarnetState | null) {
  if (connection?.connected) return { label: 'Ansluten', tone: 'success' };
  if (connection?.status === 'pending_auth') return { label: 'Väntar på inloggning', tone: 'warning' };
  if (connection?.status === 'reauth_required') return { label: 'Kräver inloggning', tone: 'warning' };
  return { label: 'Inte ansluten', tone: 'neutral' };
}

export function ReportingCenterCard({
  connection, pending, onPrepareAkarnet
}: {
  connection: AkarnetState | null;
  pending: boolean;
  onPrepareAkarnet: () => Promise<void>;
}) {
  const [providers, setProviders] = useState<ReportingCenterProvider[]>([]);
  const [selected, setSelected] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [message, setMessage] = useState('');
  const [error, setError] = useState('');

  useEffect(() => {
    let active = true;
    getReportingCenters().then(data => {
      if (!active) return;
      setProviders(data.providers);
      setSelected(data.selectedProviderId);
    }).catch(err => {
      if (active) setError(err instanceof Error ? err.message : 'Kunde inte hämta redovisningscentraler.');
    }).finally(() => { if (active) setLoading(false); });
    return () => { active = false; };
  }, []);

  const choose = async (providerId: string) => {
    if (saving || selected === providerId) return;
    setSaving(true); setError(''); setMessage('');
    try {
      const result = await selectReportingCenter(providerId);
      setSelected(result.selectedProviderId);
      setMessage(result.message);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Valet kunde inte sparas.');
    } finally { setSaving(false); }
  };

  const current = providers.find(p => p.id === selected);
  const akarnet = akarnetStatus(connection);

  return <section className="portal-panel taxora-center-card" aria-labelledby="taxora-center-heading">
    <span className="portal-step">02 · REDOVISNINGSCENTRAL</span>
    <h2 id="taxora-center-heading">Välj redovisningscentral</h2>
    {loading ? <p className="portal-muted">Hämtar valbara centraler …</p> : <>
      <fieldset className="taxora-center-options" disabled={saving}>
        <legend>Vilken central vill du hantera?</legend>
        {providers.map(provider => {
          const status = provider.id === 'akarnet' ? akarnet : { label: 'Kommer senare', tone: 'neutral' };
          return <label key={provider.id} className={`taxora-center-option${selected === provider.id ? ' is-selected' : ''}`}>
            <input type="radio" name="reporting-center" value={provider.id}
              checked={selected === provider.id} onChange={() => { void choose(provider.id); }}/>
            <span className="taxora-center-option-content">
              <strong>{provider.name}</strong>
              <small>{provider.description}</small>
            </span>
            <span className={`taxora-chip taxora-chip-${status.tone}`}>{status.label}</span>
          </label>;
        })}
      </fieldset>
      {selected === 'akarnet' && <>
        {connection?.status === 'pending_auth'
          ? <p className="taxora-center-help">Åkarnets inloggningsflöde återstår att integrera. Ingen rapport hämtas ännu.</p>
          : !connection?.connected && <button type="button" className="portal-minor-action"
            disabled={pending || saving} onClick={() => { void onPrepareAkarnet(); }}>
            {pending ? 'Sparar …' : 'Förbered Åkarnet-anslutning'}
          </button>}
        {connection?.lastExportedAt && <p className="portal-muted">Senaste registrerade hämtning: {new Date(connection.lastExportedAt).toLocaleDateString('sv-SE')}</p>}
      </>}
      {current && selected !== 'akarnet' &&
        <p className="taxora-center-help">Du har valt {current.name}. Koppling och automatisk hämtning för denna källa är ännu inte tillgängliga.</p>}
      {!selected && providers.length > 0 && <p className="taxora-center-help">Välj en central för att komma igång.</p>}
      <p className="taxora-center-footnote">Valet byter inte ditt befintliga konto. Taxora ska kunna hantera flera centraler när deras integrationer är färdiga.</p>
    </>}
    {message && <p className="taxora-inline-success" role="status">{message}</p>}
    {error && <p className="taxora-inline-error" role="alert">{error}</p>}
  </section>;
}
