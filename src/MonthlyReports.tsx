import { useEffect, useMemo, useState } from 'react';
import { getReportSummary, reportDownloadUrl } from './connectionApi';
import type { ReportSummary } from './connectionApi';
import type { Report, SyncRun } from './connectionApi';

type Status = { label: string; tone: 'success' | 'warning' | 'error' | 'neutral'; completed: boolean; empty: boolean };

const monthFormatter = new Intl.DateTimeFormat('sv-SE', { month: 'long', year: 'numeric', timeZone: 'UTC' });

export function reportStatus(status?: string): Status {
  switch (status?.toLowerCase()) {
    case 'completed_empty':
    case 'no_activity':
      return { label: 'Hämtad – ingen aktivitet', tone: 'success', completed: true, empty: true };
    case 'completed':
    case 'verified':
      return { label: 'Hämtad', tone: 'success', completed: true, empty: false };
    case 'queued':
      return { label: 'Väntar på hämtning', tone: 'warning', completed: false, empty: false };
    case 'awaiting_login':
    case 'reauth_required':
      return { label: 'Kräver inloggning', tone: 'warning', completed: false, empty: false };
    case 'failed':
    case 'error':
      return { label: 'Misslyckad', tone: 'error', completed: false, empty: false };
    case 'fetching':
      return { label: 'Hämtas', tone: 'warning', completed: false, empty: false };
    case 'validating':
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

export function MonthlyReports({ reports, activeRun, onCollectMonth, pendingPeriod }: {
  reports: Report[]; activeRun?: SyncRun | null;
  onCollectMonth: (period: string) => Promise<void>;
  pendingPeriod: string | null;
}) {
  // Month boundaries follow Sweden, not the browser's current time zone.
  const currentParts = new Intl.DateTimeFormat('en-GB', {
    year: 'numeric', month: 'numeric', timeZone: 'Europe/Stockholm'
  }).formatToParts(new Date());
  const currentYear = Number(currentParts.find(p => p.type === 'year')?.value);
  const currentMonth = Number(currentParts.find(p => p.type === 'month')?.value);
  // Two complete calendar years back, PLUS the current year.
  // In November 2026 this means Jan 2024 through Oct 2026.
  const availableYears = [currentYear, currentYear - 1, currentYear - 2];
  const [year, setYear] = useState(currentYear);
  const [showAll, setShowAll] = useState(false);
  const [summaries, setSummaries] = useState<Record<string, ReportSummary>>({});
  useEffect(() => {
    let cancelled = false;
    const files = reports.filter(r => r.source.toLowerCase() === 'akarnet' && r.hasFile);
    Promise.all(files.map(async r => {
      try { return [r.id, await getReportSummary(r.id)] as const; }
      catch { return null; }
    })).then(items => {
      if (!cancelled) setSummaries(Object.fromEntries(items.filter((x): x is readonly [string, ReportSummary] => x !== null)));
    });
    return () => { cancelled = true; };
  }, [reports]);
  const money = (value: number) => new Intl.NumberFormat('sv-SE', { maximumFractionDigits: 2, minimumFractionDigits: 0 }).format(value) + ' kr';

  const byMonth = useMemo(() => {
    const map = new Map<string, Report>();
    for (const report of reports) {
      if (report.source.toLowerCase() !== 'akarnet') continue;
      const month = reportMonth(report.period);
      if (month) map.set(month, report);
    }
    return map;
  }, [reports]);

  const rows = useMemo(() => {
    const lastMonth = year === currentYear ? currentMonth - 1 : year < currentYear ? 12 : 0;
    return Array.from({ length: lastMonth }, (_, i) => {
      const number = lastMonth - i;
      const date = new Date(Date.UTC(year, number - 1, 1));
      const key = `${year}-${String(number).padStart(2, '0')}`;
      const report = byMonth.get(key);
      return {
        key,
        label: monthFormatter.format(date).replace(/^./, ch => ch.toUpperCase()),
        status: reportStatus(report?.status ?? (activeRun?.period.startsWith(key) ? activeRun.state : undefined)),
        report,
        collecting: activeRun?.period.startsWith(key) &&
          ['queued', 'awaiting_login', 'fetching', 'validating'].includes(activeRun.state),
      };
    });
  }, [year, currentMonth, currentYear, byMonth, activeRun]);

  const changeYear = (next: number) => { setYear(next); setShowAll(false); };
  // Older years are fully visible by default so January is always reachable.
  const visibleRows = (showAll || year < currentYear) ? rows : rows.slice(0, 6);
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
            <td data-label="Körpass">{row.report && summaries[row.report.id] ? summaries[row.report.id].shiftCount : row.status.empty ? '0' : '–'}</td>
            <td data-label="Totalt inkört">{row.report && summaries[row.report.id] ? money(summaries[row.report.id].paidGross) : row.status.empty ? '0 kr' : '–'}</td>
            <td data-label="Moms (6 %)">{row.report && summaries[row.report.id] ? money(summaries[row.report.id].paidVat) : row.status.empty ? '0 kr' : '–'}</td>
            <td className="taxora-mobile-status" data-label="Status"><StatusChip status={row.status}/>{row.report && summaries[row.report.id] && <span className="taxora-calculated-note">Beräknat från Excel · Bom {summaries[row.report.id].bomCount} ({money(summaries[row.report.id].bomGross)}) exkluderat</span>}</td>
            <td className="taxora-mobile-actions" data-label="Underlag">
              <div className="taxora-report-actions">
                {row.status.empty ?
                  <span className="taxora-no-report-file" title="Månaden är verifierat tom. Ingen Excel-fil finns.">Ingen fil</span> :
                  row.report?.hasFile ?
                  <a href={reportDownloadUrl(row.report.id)} download aria-label={`Ladda ned underlag för ${row.label}`} title="Ladda ned Excel-underlag"><MonthIcon name="download"/></a> :
                  <button type="button" disabled title="Ingen Excel-fil tillgänglig ännu" aria-label={`Ladda ned underlag för ${row.label} (inte tillgängligt ännu)`}><MonthIcon name="download"/></button>}
                <button type="button" disabled title="Förhandsgranskning är inte tillgänglig ännu" aria-label={`Visa underlag för ${row.label} (inte tillgängligt ännu)`}><MonthIcon name="eye"/></button>
                <button type="button" className="taxora-collect-month" disabled={
                  pendingPeriod !== null || (!!activeRun && ['queued','awaiting_login','fetching','validating'].includes(activeRun.state))
                } aria-busy={pendingPeriod === row.key}
                  onClick={() => { void onCollectMonth(row.key); }}
                  title={row.report?.hasFile ? 'Hämta om denna månad' : 'Hämta denna månad från Åkarnet'}>
                  {row.collecting || pendingPeriod === row.key ? 'Hämtas …' : row.report?.hasFile || row.status.empty ? 'Hämta om' : 'Hämta'}
                </button>
              </div>
            </td>
          </tr>)}
        </tbody>
      </table>
    </div>
    {year === currentYear && rows.length > 6 && <button type="button" className="taxora-show-months" onClick={() => setShowAll(value => !value)}>
      {showAll ? 'Visa färre månader' : `Visa alla månader (${rows.length})`} <span aria-hidden="true">›</span>
    </button>}
    <p className="taxora-report-hint">Du kan bläddra från januari {currentYear - 2} till senast avslutade månad. Belopp och körpass visas efter kontroll av originalfilens struktur och kontrollsumma. Totalt inkört avser registrerade appbetalningar, exklusive Bom. En verifierat tom månad får status Hämtad – ingen aktivitet utan Excel-fil. För äldre månader används Åkarnets Tidsintervall. Om datumkontrollerna inte kan verifieras stoppas hämtningen utan att markera månaden som klar.</p>
  </section>;
}
