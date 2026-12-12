import { useEffect, useState } from 'react';
import { getReportingCenters, selectReportingCenter } from '@/features/onboarding/accountHubApi';
import type { ReportingCenterProvider } from '@/features/onboarding/accountHubApi';

export function ReportingCenterCard({ busy }: { busy: boolean }) {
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
    if (saving || busy || selected === providerId) return;
    setSaving(true); setError(''); setMessage('');
    try {
      const result = await selectReportingCenter(providerId);
      setSelected(result.selectedProviderId);
      setMessage(result.message);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Valet kunde inte sparas.');
    } finally { setSaving(false); }
  };

  return <section className="portal-panel taxora-center-card" aria-labelledby="taxora-center-heading">
    <span className="portal-step">02 · REDOVISNINGSCENTRAL</span>
    <h2 id="taxora-center-heading">Välj din redovisningscentral</h2>
    {loading ? <p className="portal-muted">Hämtar centraler …</p> : <>
      <fieldset className="taxora-center-options" disabled={saving || busy}>
        <legend>Välj redovisningscentral</legend>
        {providers.map(provider => {
          const status = provider.id === 'akarnet' ? { label: 'Filimport', tone: 'success' }
            : { label: 'Kommer senare', tone: 'neutral' };
          return <label key={provider.id}
              className={`taxora-center-option${selected === provider.id ? ' is-selected' : ''}`}>
            <input type="radio" name="reporting-center" value={provider.id}
              checked={selected === provider.id}
              onChange={() => { void choose(provider.id); }}/>
            <span className="taxora-center-option-content">
              <strong>{provider.name}</strong>
              <small>{provider.description}</small>
            </span>
            <span className={`taxora-chip taxora-chip-${status.tone}`}>{status.label}</span>
          </label>;
        })}
      </fieldset>
      {selected === 'akarnet' && <p className="taxora-center-help">Exportera Excel från Åkarnet och ladda upp filen under bokföringsunderlag.</p>}
      {selected === 'novacab' && <p className="taxora-center-help">
        Novacab kan väljas, men stöd för rapportimport kommer senare.
      </p>}
      {!selected && <p className="taxora-center-help">Välj central för att komma igång.</p>}
      <p className="taxora-center-footnote">
        Valet ändrar bara vilken central du valt i Taxora. Inga befintliga rapporter tas bort.
      </p>
    </>}
    {message && <p className="taxora-inline-success" role="status">{message}</p>}
    {error && <p className="taxora-inline-error" role="alert">{error}</p>}
  </section>;
}
