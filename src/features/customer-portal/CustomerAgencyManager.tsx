import { useCallback, useEffect, useState } from 'react';
import { agencyApi } from '@/features/agency-portal/agencyApi';
import type { AgencySelection, CustomerAgencyInvitation, DirectoryAgency } from '@/features/agency-portal/agencyApi';

function errorMessage(error: unknown): string {
  return error instanceof Error ? error.message : 'Ett okänt fel uppstod.';
}

/** Taxiföretagarens enda yta för redovisningsbyråer – aldrig byråadministration. */
export function CustomerAgencyManager({ onChange }: { onChange?: () => Promise<void> }) {
  const [selection, setSelection] = useState<AgencySelection>({ status: 'none' });
  const [directory, setDirectory] = useState<DirectoryAgency[]>([]);
  const [invitations, setInvitations] = useState<CustomerAgencyInvitation[]>([]);
  const [selectedAgency, setSelectedAgency] = useState('');
  const [showInvite, setShowInvite] = useState(false);
  const [email, setEmail] = useState('');
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState('');
  const [error, setError] = useState('');

  const refresh = useCallback(async () => {
    const [current, firms, incoming] = await Promise.all([
      agencyApi.selection(), agencyApi.directory(), agencyApi.incoming()
    ]);
    setSelection(current);
    setDirectory(firms);
    setInvitations(incoming);
  }, []);

  useEffect(() => {
    let mounted = true;
    refresh().catch((cause: unknown) => {
      if (mounted) setError(errorMessage(cause));
    }).finally(() => { if (mounted) setLoading(false); });
    return () => { mounted = false; };
  }, [refresh]);

  const run = async (action: () => Promise<{ message: string }>, done?: () => void) => {
    setBusy(true);
    setNotice('');
    setError('');
    try {
      const result = await action();
      await refresh();
      await onChange?.();
      setNotice(result.message);
      done?.();
    } catch (cause: unknown) {
      setError(errorMessage(cause));
    } finally {
      setBusy(false);
    }
  };

  const hasLink = selection.status !== 'none';

  return <section className="agency-hub" aria-label="Hantera redovisningsbyrå">
    <div className="agency-heading">
      <span className="portal-step">REDOVISNING</span>
      <h2>Din redovisningsbyrå</h2>
      <p>Välj en byrå eller svara på en inbjudan. Du bestämmer vem som får tillgång till underlagen.</p>
    </div>
    {notice && <div className="agency-alert" role="status">{notice}</div>}
    {error && <div className="agency-alert agency-error" role="alert">{error}</div>}
    {loading ? <div className="agency-body"><p>Hämtar byråuppgifter …</p></div> :
      <div className="agency-body">
        {invitations.length > 0 && <section aria-labelledby="customer-invites-heading">
          <h3 id="customer-invites-heading">Inbjudningar från byråer <span className="agency-count">{invitations.length}</span></h3>
          <p className="portal-muted">Ingenting delas förrän du accepterar. Du kan bara ha en aktiv byråkoppling åt gången.</p>
          <div className="agency-table-wrap">
            <table className="agency-table">
              <thead><tr><th>Redovisningsbyrå</th><th>Åtgärd</th></tr></thead>
              <tbody>{invitations.map(invitation => <tr key={invitation.id}>
                <td><strong>{invitation.agencyName}</strong>
                  {invitation.directoryStatus !== 'approved' && <div className="portal-muted">Inte kataloggranskad av Taxora</div>}</td>
                <td><div className="agency-row-actions">
                  <button className="agency-primary agency-small" type="button" disabled={busy || hasLink}
                    title={hasLink ? 'Avsluta befintlig byråkoppling först' : undefined}
                    onClick={() => void run(() => agencyApi.acceptCustomerInvitation(invitation.id))}>Acceptera</button>
                  <button className="portal-minor-action agency-small" type="button" disabled={busy}
                    onClick={() => void run(() => agencyApi.declineCustomerInvitation(invitation.id))}>Avböj</button>
                </div></td>
              </tr>)}</tbody>
            </table>
          </div>
        </section>}
        {invitations.length > 0 && <div className="agency-section-divider" />}
        {hasLink ? <div className="agency-current">
          <span className="portal-step">NUVARANDE KOPPLING</span>
          <h3>{selection.agencyName || selection.invitedEmail || 'Redovisningsbyrå'}</h3>
          <p><strong>Status:</strong> {selection.status === 'active' ? 'Ansluten – byrån kan läsa dina rapporter' : 'Inväntar godkännande'}</p>
          <p className="portal-muted">{selection.status === 'active'
            ? 'Du kan när som helst återkalla byråns tillgång till dina underlag.'
            : 'Dina rapporter delas inte innan förfrågan accepterats.'}</p>
          <button className="portal-minor-action" type="button" disabled={busy}
            onClick={() => {
              if (window.confirm('Vill du avsluta kopplingen eller avbryta förfrågan?'))
                void run(agencyApi.revoke);
            }}>{selection.status === 'active' ? 'Återkalla åtkomst' : 'Avbryt förfrågan'}</button>
        </div> : <>
          <h3>Sök efter din redovisningsbyrå</h3>
          <p className="portal-muted">Din förfrågan skickas till byrån. Byrån behöver godkänna innan några rapporter delas.</p>
          <label htmlFor="taxora-agency-select">Redovisningsbyrå</label>
          <select id="taxora-agency-select" value={selectedAgency} onChange={event => setSelectedAgency(event.target.value)}>
            <option value="">Välj redovisningsbyrå …</option>
            {directory.map(agency => <option key={agency.id} value={agency.id}>{agency.name}</option>)}
          </select>
          {directory.length === 0 && <p className="portal-muted">Inga kataloggranskade byråer finns ännu. Du kan bjuda in din ekonom via e-post.</p>}
          <button className="agency-primary" type="button" disabled={busy || !selectedAgency}
            onClick={() => void run(() => agencyApi.select(selectedAgency))}>Skicka förfrågan</button>
          <div className="agency-separator">Hittar du inte din byrå?</div>
          <button type="button" className="portal-minor-action" aria-expanded={showInvite}
            onClick={() => setShowInvite(value => !value)}>{showInvite ? 'Dölj inbjudan' : 'Bjud in via e-post'}</button>
          {showInvite && <form className="agency-form" onSubmit={event => {
            event.preventDefault();
            void run(() => agencyApi.invite(email), () => setEmail(''));
          }}>
            <label htmlFor="accountant-email">Redovisningsekonomens e-postadress</label>
            <input id="accountant-email" type="email" required maxLength={254}
              placeholder="ekonom@byra.se" value={email} onChange={event => setEmail(event.target.value)} />
            <button className="agency-primary" disabled={busy || !email.trim()} type="submit">Skicka inbjudan</button>
          </form>}
        </>}
      </div>}
  </section>;
}
