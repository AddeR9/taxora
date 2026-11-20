import { useEffect, useMemo, useState } from 'react';
import { HistoricalReportRequest } from './HistoricalReportRequest';
import { getReportJobs } from './reportSyncApi';
import type { ReportSyncJob } from './reportSyncApi';
import type { Report } from './connectionApi';

type Status = { label: string; tone: 'success' | 'warning' | 'error' | 'neutral'; completed: boolean; empty: boolean };

const monthFormatter = new Intl.DateTimeFormat('sv-SE', { month: 'long', timeZone: 'UTC' });

export function reportStatus(status?: string): Status {
  switch (status?.toLowerCase()) {
    case 'completed_empty':
    case 'no_activity':
      return { label: 'Hämtad – ingen aktivitet', tone: 'success', completed: true, empty: true };
    case 'completed':
    case 'verified':
      return { label: 'Hämtad', tone: 'success', completed: true, empty: false };
    case 'awaiting_connection':
      return { label: 'Anslut Åkarnet', tone: 'warning', completed: false, empty: false };
    case 'queued':
      return { label: 'Väntar på hämtning', tone: 'warning', completed: false, empty: false };
    case 'running':
      return { label: 'Hämtas', tone: 'warning', completed: false, empty: false };
    case 'reauth_required':
      return { label: 'Kräver inloggning', tone: 'warning', completed: false, empty: false };
    case 'failed':
    case 'error':
      return { label: 'Misslyckad', tone: 'error', completed: false, empty: false };
    case 'pending_review':
    case 'downloaded':
    case 'processing':
      return { label: 'Under kontroll', tone: 'warning', completed: false, empty: false };
    default:
      return { label: status ? 'Status okänd' : 'Inte hämtad', tone: 'neutral', completed: false, empty: false };
  }
}

function reportMonth(period: string): string | null {
  const match = /^(\d{4})-(0[1-9]|1[0-2])(?:-\d{2})?$/.exec(period);
  return match ? `${match[1]}-${match[2]}` : null;
}

function MonthIcon({ name }: { name: 'download' | 'eye' | 'check' | 'clock' | 'alert' }) {
  const paths: Record<typeof name, React.ReactNode> = {
    download: <><path d="M12 3v12m-4-4 4 4 4-4M4 17v4h16v-4" /></>,
    eye: <><path d="M2 12s3.6-6 10-6 10 6 10 6-3.6 6-10 6S2 12 2 12Z" /><circle cx="12" cy="12" r="2.5" /></>,
    check: <path d="m5 12 4 4L19 6" />,
    clock: <><circle cx="12" cy="12" r="9" /><path d="M12 7v5l3 2" /></>,
    alert: <><circle cx="12" cy="12" r="9" /><path d="M12 7v6m0 4h.01" /></>,
  };
  return <svg width="17" height="17" viewBox="0 0 24 24" aria-hidden="true" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round">{paths[name]}</svg>;
}

export function StatusChip({ status }: { status: Status }) {
  return <span className={`taxora-chip taxora-chip-${status.tone}`}>
    <MonthIcon name={status.tone === 'success' ? 'check' : status.tone === 'error' ? 'alert' : 'clock'} />
    {status.label}
  </span>;
}

export function MonthlyReports({ reports }: { reports: Report[] }) {
  const today = new Date();
  const currentYear = today.getFullYear();
  const currentMonth = today.getMonth() + 1;
  const availableYears = useMemo(() => {
    const years = new Set<number>([currentYear, currentYear - 1]);
    reports.forEach(report => {
      const month = reportMonth(report.period);
      if (month) years.add(Number(month.slice(0, 4)));
    });
    return [...years].sort((a, b) => b - a);
  }, [reports, currentYear]);
  const [year, setYear] = useState(currentYear);
  const [showAll, setShowAll] = useState(false);
  const [jobs, setJobs] = useState<ReportSyncJob[]>([]);
  const [jobError, setJobError] = useState('');

  const refreshJobs = async () => {
    try { setJobs(await getReportJobs()); setJobError(''); }
    catch (e) { setJobError(e instanceof Error ? e.message : 'Kunde inte hämta status för beställningar.'); }
  };
  useEffect(() => { void refreshJobs(); }, []);

  const byMonth = useMemo(() => {
    const map = new Map<string, Report>();
    for (const report of reports) {
      if (report.source.toLowerCase() !== 'akarnet') continue;
      const month = reportMonth(report.period);
      if (month) map.set(month, report);
    }
    return map;
  }, [reports]);

  const jobsByMonth = useMemo(() => new Map<string, ReportSyncJob>(jobs.filter(j => j.source === 'akarnet')
    .map(j => [j.period, j] as const)), [jobs]);

  const rows = useMemo(() => {
    const lastMonth = year === currentYear ? currentMonth - 1 : year < currentYear ? 12 : 0;
    return Array.from({ length: lastMonth }, (_, i) => {
      const number = lastMonth - i;
      const date = new Date(Date.UTC(year, number - 1, 1));
      const key = `${year}-${String(number).padStart(2, '0')}`;
      const report = byMonth.get(key);
      const job = jobsByMonth.get(key);
      const savedStatus = reportStatus(report?.status);
      const status = savedStatus.completed ? savedStatus : reportStatus(job?.status || report?.status);
      return {
        key,
        label: monthFormatter.format(date).replace(/^./, ch => ch.toUpperCase()),
        status,
        inQueue: Boolean(job && ['queued', 'running', 'reauth_required', 'awaiting_connection', 'failed'].includes(job.status)),
        jobStatus: job?.status ?? null,
      };
    });
  }, [year, currentMonth, currentYear, byMonth, jobsByMonth]);

  const changeYear = (next: number) => { setYear(next); setShowAll(false); };
  const visibleRows = showAll ? rows : rows.slice(0, 6);
  const position = availableYears.indexOf(year);

  return <section className="taxora-reports-card" aria-labelledby="taxora-monthly-title">
    <div className="taxora-reports-heading">
      <h2 id="taxora-monthly-title">Månadsrapporter</h2>
      <div className="taxora-year-picker" aria-label="Välj rapportår">
        <button type="button" aria-label="Föregående år" onClick={() => changeYear(availableYears[position + 1])}
          disabled={position === availableYears.length - 1} className="taxora-year-arrow">‹</button>
        <select value={year} aria-label="Rapportår" onChange={event => changeYear(Number(event.target.value))}>
          {availableYears.map(option => <option value={option} key={option}>{option}</option>)}
        </select>
        <button type="button" aria-label="Nästa år" onClick={() => changeYear(availableYears[position - 1])}
          disabled={position <= 0} className="taxora-year-arrow">›</button>
      </div>
    </div>
    <HistoricalReportRequest onQueued={refreshJobs}/>
    {jobError && <p className="taxora-request-error" role="alert">{jobError}</p>}
    <div className="taxora-report-table-scroll">
      <table className="taxora-report-table">
        <thead><tr>
          <th scope="col">Månad</th>
          <th scope="col">Körpass</th>
          <th scope="col">Totalt inkört</th>
          <th scope="col">Moms (6 %)</th>
          <th scope="col">Status</th>
          <th scope="col">Underlag</th>
        </tr></thead>
        <tbody>
          {visibleRows.length === 0 && <tr><td colSpan={6} className="taxora-empty-state">Inga avslutade månader för det valda året ännu.</td></tr>}
          {visibleRows.map(row => <tr key={row.key}>
            <th scope="row">{row.label}</th>
            <td>{row.status.empty ? '0' : '–'}</td>
            <td>{row.status.empty ? '0 kr' : '–'}</td>
            <td>{row.status.empty ? '0 kr' : '–'}</td>
            <td><StatusChip status={row.status}/>{row.inQueue && row.status.completed && <span className="taxora-refresh-pending">Ny hämtning väntar</span>}</td>
            <td>
              <div className="taxora-report-actions">
                <button type="button" disabled title="Nedladdning aktiveras när dokumentlagret är anslutet" aria-label={`Ladda ned underlag för ${row.label} (inte tillgängligt ännu)`}><MonthIcon name="download"/></button>
                <button type="button" disabled title="Förhandsgranskning är inte tillgänglig ännu" aria-label={`Visa underlag för ${row.label} (inte tillgängligt ännu)`}><MonthIcon name="eye"/></button>
              </div>
            </td>
          </tr>)}
        </tbody>
      </table>
    </div>
    <div className="taxora-mobile-months" aria-label="Månadsrapporter i mobilvy">
      {visibleRows.map(row => <article className="taxora-mobile-month" key={row.key}>
        <div className="taxora-mobile-month-top">
          <strong>{row.label}</strong>
          <StatusChip status={row.status}/>
        </div>
        <p>{row.status.empty ? '0 körpass · Ingen aktivitet' : row.status.completed ? 'Rapport klar. Öppna underlag aktiveras när dokumentlagret finns.' : 'Rapporten har ännu inte verifierats.'}</p>
        {row.inQueue && row.status.completed && <p className="taxora-mobile-note">Ny hämtning väntar. Det tidigare underlaget finns kvar.</p>}
      </article>)}
    </div>
    {rows.length > 6 && <button type="button" className="taxora-show-months" onClick={() => setShowAll(value => !value)}>
      {showAll ? 'Visa färre månader' : `Visa alla månader (${rows.length})`} <span aria-hidden="true">›</span>
    </button>}
    <p className="taxora-report-hint">Belopp och körpass visas när dessa uppgifter finns i Taxora. En tom månad räknas som hämtad först när den har verifierats.</p>
  </section>;
}
