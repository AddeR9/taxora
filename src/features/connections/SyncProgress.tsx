import type { SyncRun } from '@/features/connections/connectionApi';

const inProgress = new Set(['queued', 'fetching', 'validating']);

export function isSyncActive(run: SyncRun | null): boolean {
  return run !== null && inProgress.has(run.state);
}

function monthName(period: string): string {
  // PostgreSQL DateOnly is serialized YYYY-MM-DD, independently of browser time zone.
  const match = /^(\d{4})-(\d{2})-\d{2}$/.exec(period);
  if (!match) return 'månadens';
  const date = new Date(Date.UTC(Number(match[1]), Number(match[2]) - 1, 1));
  return new Intl.DateTimeFormat('sv-SE', {
    month: 'long', year: 'numeric', timeZone: 'UTC'
  }).format(date);
}

function details(run: SyncRun) {
  const month = monthName(run.period);
  switch (run.state) {
    case 'queued':
      return { title: 'Hämtningen väntar på att starta', detail: `Taxora har lagt ${month} i kön.`, busy: true };
    case 'awaiting_login':
      return { title: 'Väntar på inloggning i Åkarnet', detail: `Logga in i Chrome-fönstret så fortsätter hämtningen av ${month} automatiskt.`, busy: false };
    case 'fetching':
      return { title: `Hämtar ${month}`, detail: 'Taxora hämtar uppgifterna från Åkarnet.', busy: true };
    case 'validating':
      return { title: `Kontrollerar underlaget för ${month}`, detail: 'Vi kontrollerar rapporten innan den kan markeras som klar.', busy: true };
    case 'completed':
      return { title: `Rapporten för ${month} är hämtad`, detail: 'Excel-filen är sparad. Innehållet behöver fortfarande granskas för bokföring.', busy: false };
    case 'completed_empty':
      return { title: `Inga körningar för ${month}`, detail: 'Perioden är kontrollerad och markerad som hämtad utan körningar.', busy: false };
    case 'failed':
      return {
        title: `Hämtningen av ${month} misslyckades`,
        detail: run.failureCode === 'worker_timeout'
          ? 'Hämtningen avbröts automatiskt efter åtta minuter. Du kan försöka igen.'
          : run.failureCode === 'worker_interrupted'
            ? 'Hämtningen avbröts när Taxora startades om. Du kan försöka igen.'
            : run.failureCode === 'session_expired' ||
              run.failureCode === 'session_expired_or_account_mismatch' ||
              run.failureCode === 'account_mismatch'
              ? 'Åkarnet-sessionen saknas eller tillhör ett annat konto. Anslut Åkarnet på nytt innan du försöker igen.'
              : run.failureCode === 'worker_unavailable'
                ? 'Taxoras rapporttjänst svarar inte just nu. Försök igen.'
                : run.failureCode === 'invalid_report' || run.failureCode === 'conflicting_report_data'
                  ? 'Excel-filen kunde inte verifieras säkert. Ingen ny rapport har markerats som klar.'
            : run.failureCode === 'login_failed_or_timeout'
              ? 'Inloggningen i Åkarnet slutfördes inte. Logga in på nytt och försök igen.'
              : 'Taxora kunde inte slutföra hämtningen. Försök igen när anslutningen fungerar.',
        busy: false
      };
  }
}

export function SyncProgress({ run }: { run: SyncRun }) {
  const status = details(run);
  const userStarted = run.trigger === 'first_connection' || run.trigger === 'reauthentication' || run.trigger === 'manual' || run.trigger === 'manual_cloud';
  const compact = !userStarted;
  const stage = run.state === 'fetching' ? 1 : run.state === 'validating' ? 2 : run.state.startsWith('completed') ? 3 : 0;

  return <section className={compact ? 'portal-sync portal-sync-compact' : 'portal-sync'}
    aria-label="Status för rapporthämtning" aria-live="polite" aria-atomic="true">
    <div className="portal-sync-heading">
      {status.busy ? <span className="portal-sync-spinner" aria-hidden="true" /> :
        <span className={run.state === 'failed' ? 'portal-sync-marker portal-sync-marker-error' :
          run.state === 'awaiting_login' ? 'portal-sync-marker' : 'portal-sync-marker portal-sync-marker-done'}
          aria-hidden="true">{run.state.startsWith('completed') ? '✓' : '!'}</span>}
      <div>
        <strong>{status.title}</strong>
        <p>{status.detail}</p>
      </div>
    </div>
    {!compact && <div className="portal-sync-stages" aria-label="Hämtningens steg">
      {['Verifiera konto', 'Hämta rapport', 'Kontrollera underlag'].map((label, index) =>
        <div className={`portal-sync-stage ${stage > index ? 'portal-sync-stage-done' : stage === index && status.busy ? 'portal-sync-stage-current' : ''}`}
          key={label}>
          <span aria-hidden="true">{stage > index ? '✓' : index + 1}</span>{label}
        </div>)}
    </div>}
    {status.busy && !compact && <p className="portal-sync-note">Du kan fortsätta använda Taxora medan hämtningen pågår.</p>}
  </section>;
}
