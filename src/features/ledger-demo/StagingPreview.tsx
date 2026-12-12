import { useState } from 'react';
import type { FormEvent } from 'react';
import '@/shared/ui/dashboard.css';
import '@/features/ledger-demo/staging-preview.css';
import { LedgerPreview } from '@/features/ledger-demo/LedgerPreview';

// Deliberately isolated from Taxora's authenticated application and API clients.
// It never reads sessions, sends login requests or creates accounting reports.
export default function StagingPreview() {
  const [ledgerDemo, setLedgerDemo] = useState(false);
  const [companyName, setCompanyName] = useState('Exempel Taxi AB');
  const [firstName, setFirstName] = useState('Test');
  const [lastName, setLastName] = useState('Företagare');
  const [center, setCenter] = useState<'akarnet' | 'novacab'>('akarnet');
  const [notice, setNotice] = useState('');

  const simulateSave = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    setNotice('Demoläge: fälten har ändrats i webbläsaren men inga uppgifter har sparats.');
  };

  return <div className="portal-shell">
    <header className="portal-header">
      <div className="portal-header-inner">
        <div className="logo" aria-label="Taxora">
          <svg className="logo-mark" viewBox="0 0 70 62" aria-hidden="true">
            <path d="M21 3h19c2.2 0 3.4 2.3 2.2 4.2L19 58H2.7c-2.1 0-3.4-2.3-2.2-4.2L18.8 5.2A3.4 3.4 0 0 1 21 3Z" fill="#0C2344" />
            <path d="M47 29h19c2.3 0 3.5 2.4 2.1 4.3L51 58H31.7c-2.2 0-3.4-2.4-2.1-4.3l14.6-22.7A3.5 3.5 0 0 1 47 29Z" fill="#F6C844" />
          </svg>
          <span>Taxora</span>
        </div>
        <span className="portal-header-label">Kundportal</span>
        <span className="staging-environment">TESTMILJÖ</span>
      </div>
    </header>

    <main className="portal-main taxora-dashboard">
      <button className="ledger-secondary ledger-demo-switch" type="button" onClick={() => setLedgerDemo(v => !v)}>{ledgerDemo ? 'Tillbaka till underlagsdemo' : 'Bokföring · Demo'}</button>
      {ledgerDemo ? <LedgerPreview/> : <>
      <span className="eyebrow">FÖRHANDSVISNING · DEVELOP</span>
      <h1>Översikt</h1>
      <p className="portal-intro">Förhandsgranska Taxoras kundportal från mobil eller dator.</p>
      <div className="staging-disclaimer" role="note">
        <strong>Detta är en demo med påhittade uppgifter.</strong> Inga konton, sessioner eller rapporter hämtas från Åkarnet.
        Ändringar sparas inte och inga uppgifter skickas till en server.
      </div>

      <div className="portal-panels taxora-summary-cards">
        <section className="portal-panel taxora-profile-card" aria-labelledby="demo-account-heading">
          <span className="portal-step">01 · KONTO</span>
          <h2 id="demo-account-heading">Ditt Taxora-konto</h2>
          <form onSubmit={simulateSave} className="taxora-profile-form">
            <div className="taxora-profile-fields">
              <label className="taxora-company-field">
                <span>Bolagsnamn</span>
                <input type="text" autoComplete="off" maxLength={160} required
                  value={companyName} onChange={event => setCompanyName(event.target.value)} />
              </label>
              <label><span>Förnamn</span>
                <input type="text" autoComplete="off" maxLength={80} required
                  value={firstName} onChange={event => setFirstName(event.target.value)} />
              </label>
              <label><span>Efternamn</span>
                <input type="text" autoComplete="off" maxLength={80} required
                  value={lastName} onChange={event => setLastName(event.target.value)} />
              </label>
            </div>
            <p className="taxora-profile-email">E-post: <strong>demo@example.test</strong></p>
            <button type="submit" className="portal-minor-action">Simulera spara</button>
          </form>
          {notice && <p className="staging-demo-notice" role="status">{notice}</p>}
        </section>

        <section className="portal-panel taxora-center-card" aria-labelledby="demo-center-heading">
          <span className="portal-step">02 · REDOVISNINGSCENTRAL</span>
          <h2 id="demo-center-heading">Anslut din redovisningscentral</h2>
          <fieldset className="taxora-center-options">
            <legend>Välj redovisningscentral</legend>
            <label className={`taxora-center-option${center === 'akarnet' ? ' is-selected' : ''}`}>
              <input type="radio" name="demo-center" value="akarnet"
                checked={center === 'akarnet'} onChange={() => setCenter('akarnet')}/>
              <span className="taxora-center-option-content">
                <strong>Åkarnet</strong>
                <small>Bokföringsunderlag från Åkarnet</small>
              </span>
              <span className="taxora-chip taxora-chip-neutral">Demo</span>
            </label>
            <label className={`taxora-center-option${center === 'novacab' ? ' is-selected' : ''}`}>
              <input type="radio" name="demo-center" value="novacab"
                checked={center === 'novacab'} onChange={() => setCenter('novacab')}/>
              <span className="taxora-center-option-content">
                <strong>Novacab</strong>
                <small>Planerad integration</small>
              </span>
              <span className="taxora-chip taxora-chip-neutral">Kommer senare</span>
            </label>
          </fieldset>
          <p className="taxora-center-help" role="status">
            {center === 'akarnet'
              ? 'Åkarnet är valt i demon. Ingen riktig session är ansluten.'
              : 'Novacab är valt i demon. Ingen riktig anslutning görs.'}
          </p>
          <p className="taxora-center-footnote">Radiovalet gäller bara den här sidan och sparas inte.</p>
        </section>

        <section className="portal-panel" aria-labelledby="demo-reports-heading">
          <span className="portal-step">03 · RAPPORTER</span>
          <h2 id="demo-reports-heading">Dina bokföringsunderlag</h2>
          <span className="taxora-chip taxora-chip-warning">Under kontroll · exempel</span>
          <p className="portal-muted">Exempelperiod: oktober 2026</p>
        </section>
      </div>

      <div className="taxora-dashboard-grid">
        <section className="taxora-reports-card" aria-labelledby="demo-monthly-heading">
          <div className="taxora-reports-heading"><h2 id="demo-monthly-heading">Månadsrapporter</h2></div>
          <div className="taxora-report-table-scroll">
            <table className="taxora-report-table">
              <thead><tr><th scope="col">Månad</th><th scope="col">Körpass</th><th scope="col">Totalt inkört</th><th scope="col">Moms (6 %)</th><th scope="col">Status</th><th scope="col">Underlag</th></tr></thead>
              <tbody>
                <tr><th scope="row">Oktober 2026</th><td>–</td><td>–</td><td>–</td>
                  <td><span className="taxora-chip taxora-chip-warning">Under kontroll</span></td>
                  <td>Demo</td></tr>
                <tr><th scope="row">September 2026</th><td>0</td><td>0 kr</td><td>0 kr</td>
                  <td><span className="taxora-chip taxora-chip-success">Hämtad – ingen aktivitet</span></td>
                  <td>Ingen fil</td></tr>
                <tr><th scope="row">Augusti 2026</th><td>–</td><td>–</td><td>–</td>
                  <td><span className="taxora-chip taxora-chip-neutral">Inte hämtad</span></td>
                  <td>Demo</td></tr>
              </tbody>
            </table>
          </div>
          <p className="taxora-report-hint">Exempelstatusar, inga riktiga Excel-filer och inga belopp från kunder.</p>
        </section>
        <section className="taxora-connections-card" aria-labelledby="demo-connection-heading">
          <h2 id="demo-connection-heading">Anslutningar</h2>
          <div className="taxora-provider-row">
            <strong className="taxora-provider-logo taxora-provider-akarnet">åkarnet</strong>
            <div className="taxora-provider-details"><strong>Åkarnet</strong><span>Inte aktiv i demon</span></div>
            <span className="taxora-chip taxora-chip-neutral">Demo</span>
          </div>
          <div className="taxora-provider-row">
            <strong className="taxora-provider-logo taxora-provider-uber">Uber</strong>
            <div className="taxora-provider-details"><strong>Uber</strong><span>Planerad integration</span></div>
            <span className="taxora-chip taxora-chip-neutral">Kommer senare</span>
          </div>
          <div className="taxora-provider-row">
            <strong className="taxora-provider-logo taxora-provider-bolt">Bolt</strong>
            <div className="taxora-provider-details"><strong>Bolt</strong><span>Planerad integration</span></div>
            <span className="taxora-chip taxora-chip-neutral">Kommer senare</span>
          </div>
        </section>
      </div>
      <section className="taxora-accounting-card staging-agency-preview" aria-label="Redovisningsbyrå">
        <h2>Redovisningsbyrå</h2>
        <p>Ingen redovisningsbyrå är ansluten i demon. Byråhantering behöver en separat staging-backend.</p>
      </section>
      </>}
    </main>
  </div>;
}
