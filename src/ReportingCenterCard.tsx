import { useEffect, useRef, useState } from 'react';
import type { AkarnetState } from './connectionApi';
import { getReportingCenters, selectReportingCenter } from './accountHubApi';
import type { ReportingCenterProvider } from './accountHubApi';

function akarnetStatus(connection: AkarnetState | null) {
  if (connection?.status === 'reauth_required') return { label: 'Kräver inloggning', tone: 'warning' };
  if (connection?.status === 'pending_auth') return { label: 'Väntar på inloggning', tone: 'warning' };
  if (connection?.connected) return { label: 'Konto verifierat', tone: 'success' };
  return { label: 'Inte ansluten', tone: 'neutral' };
}

export type AkarnetFeedback = { tone: 'error' | 'success' | 'info'; message: string };

export function ReportingCenterCard({
  connection, busy, connecting, awaitingLogin, feedback, onConnectAkarnet
}: {
  connection: AkarnetState | null;
  busy: boolean;
  connecting: boolean;
  awaitingLogin: boolean;
  feedback: AkarnetFeedback | null;
  onConnectAkarnet: () => Promise<void>;
}) {
  const [providers, setProviders] = useState<ReportingCenterProvider[]>([]);
  const [selected, setSelected] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [message, setMessage] = useState('');
  const [error, setError] = useState('');
  const feedbackRef = useRef<HTMLParagraphElement>(null);

  useEffect(() => {
    if (!feedback || selected !== 'akarnet') return;
    const element = feedbackRef.current;
    if (!element) return;
    // Restore the user's context after the full-screen login closes.
    element.focus({ preventScroll: true });
    element.scrollIntoView({ block: 'nearest', behavior: 'instant' });
  }, [feedback, selected]);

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

  const akarnet = akarnetStatus(connection);
  const needsLogin = !connection?.sessionSaved || connection.status === 'reauth_required';

  return <section className="portal-panel taxora-center-card" aria-labelledby="taxora-center-heading">
    <span className="portal-step">02 · REDOVISNINGSCENTRAL</span>
    <h2 id="taxora-center-heading">Anslut din redovisningscentral</h2>
    {loading ? <p className="portal-muted">Hämtar centraler …</p> : <>
      <fieldset className="taxora-center-options" disabled={saving || busy}>
        <legend>Välj redovisningscentral</legend>
        {providers.map(provider => {
          const status = provider.id === 'akarnet' ? akarnet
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
      {selected === 'akarnet' && <>
        <p className="taxora-center-help" role="status">
          {connection?.sessionSaved && connection?.status !== 'reauth_required'
            ? location.hostname !== 'localhost' && location.hostname !== '127.0.0.1'
              ? 'Åkarnet-session sparad i staging. Automatisk molnhämtning av rapporter är ännu inte tillgänglig.'
              : 'Åkarnet-session sparad. Inloggningen kontrolleras vid varje hämtning.'
            : connection?.connected
              ? 'Åkarnet-kontot är verifierat, men en ny inloggning behövs för hämtning.'
              : 'Logga in på Åkarnet för att hämta bokföringsunderlag.'}
        </p>
        {needsLogin && <button type="button" className="portal-minor-action taxora-connection-action"
            aria-busy={connecting} aria-describedby={feedback ? 'akarnet-connection-feedback' : undefined} disabled={busy || saving}
            onClick={() => { void onConnectAkarnet(); }}>
            {connecting ? 'Öppnar Åkarnet …' :
              connection?.connected ? 'Återanslut Åkarnet' : 'Anslut Åkarnet'}
          </button>}
        {feedback && <p id="akarnet-connection-feedback" ref={feedbackRef} tabIndex={-1}
          className={`taxora-akarnet-feedback taxora-akarnet-feedback-${feedback.tone}`}
          role={feedback.tone === 'error' ? 'alert' : 'status'}>
          {feedback.message}
        </p>}
        {awaitingLogin && <p className="taxora-center-help" role="status">
          Logga in i Åkarnet. Taxora uppdaterar anslutningen automatiskt.
        </p>}
        {connection?.lastExportedAt && <p className="portal-muted">
          Senaste Excel-export: {new Date(connection.lastExportedAt).toLocaleDateString('sv-SE')}
        </p>}
      </>}
      {selected === 'novacab' && <p className="taxora-center-help">
        Novacab kan väljas, men hämtning är ännu inte tillgänglig. Din befintliga Åkarnet-koppling behålls.
      </p>}
      {!selected && <p className="taxora-center-help">Välj central för att komma igång.</p>}
      <p className="taxora-center-footnote">
        Valet ändrar bara vilken central du valt i Taxora. Inga befintliga sessioner eller rapporter tas bort.
      </p>
    </>}
    {message && <p className="taxora-inline-success" role="status">{message}</p>}
    {error && <p className="taxora-inline-error" role="alert">{error}</p>}
  </section>;
}
