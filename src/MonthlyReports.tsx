import { useEffect, useMemo, useState } from 'react';
import { HistoricalReportRequest } from './HistoricalReportRequest';
import { getReportJobs } from './reportSyncApi';
import type { ReportSyncJob } from './reportSyncApi';
import type { Report } from './connectionApi';
import { translatePortal, usePortalLanguage } from './portalI18n';
import type { PortalLanguage } from './portalI18n';

type Status = { label: string; tone: 'success' | 'warning' | 'error' | 'neutral'; completed: boolean; empty: boolean };

export function reportStatus(status?: string, language: PortalLanguage = 'sv'): Status {
  const t = (key: string) => translatePortal(language, key);
  switch (status?.toLowerCase()) {
    case 'completed_empty':
    case 'no_activity':
      return { label: t('report.noActivity'), tone: 'success', completed: true, empty: true };
    case 'completed':
    case 'verified':
      return { label: t('report.fetched'), tone: 'success', completed: true, empty: false };
    case 'awaiting_connection':
      return { label: t('report.connect'), tone: 'warning', completed: false, empty: false };
    case 'queued':
      return { label: t('report.queued'), tone: 'warning', completed: false, empty: false };
    case 'running':
      return { label: t('report.running'), tone: 'warning', completed: false, empty: false };
    case 'reauth_required':
      return { label: t('report.reauth'), tone: 'warning', completed: false, empty: false };
    case 'failed':
    case 'error':
      return { label: t('report.failed'), tone: 'error', completed: false, empty: false };
    case 'pending_review':
    case 'downloaded':
    case 'processing':
      return { label: t('report.review'), tone: 'warning', completed: false, empty: false };
    default:
      return { label: status ? t('report.unknown') : t('report.notFetched'), tone: 'neutral', completed: false, empty: false };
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

export function MonthlyReports({ reports, canRequestAkarnet }: { reports: Report[]; canRequestAkarnet: boolean }) {
  const { language, locale, t } = usePortalLanguage();
  const today = new Date();
  const parts = new Intl.DateTimeFormat('en-GB', { year: 'numeric', month: 'numeric', timeZone: 'Europe/Stockholm' }).formatToParts(today);
  const currentYear = Number(parts.find(p => p.type === 'year')?.value);
  const currentMonth = Number(parts.find(p => p.type === 'month')?.value);
  const monthFormatter = useMemo(() => new Intl.DateTimeFormat(locale, { month: 'long', timeZone: 'UTC' }), [locale]);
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
    catch (e) { setJobError(language === 'en' ? t('report.jobsError') : e instanceof Error ? e.message : t('report.jobsError')); }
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
      const savedStatus = reportStatus(report?.status, language);
      const status = savedStatus.completed ? savedStatus : reportStatus(job?.status || report?.status, language);
      return {
        key,
        label: monthFormatter.format(date).replace(/^./, ch => ch.toUpperCase()),
        status,
        inQueue: Boolean(job && ['queued', 'running', 'reauth_required', 'awaiting_connection', 'failed'].includes(job.status)),
        jobStatus: job?.status ?? null,
      };
    });
  }, [year, currentMonth, currentYear, byMonth, jobsByMonth, language, monthFormatter]);

  const changeYear = (next: number) => { setYear(next); setShowAll(false); };
  const visibleRows = showAll ? rows : rows.slice(0, 6);
  const position = availableYears.indexOf(year);

  return <section className="taxora-reports-card" aria-labelledby="taxora-monthly-title">
    <div className="taxora-reports-heading">
      <h2 id="taxora-monthly-title">{t('report.title')}</h2>
      <div className="taxora-year-picker" aria-label={t('report.yearLabel')}>
        <button type="button" aria-label={t('report.previousYear')} onClick={() => changeYear(availableYears[position + 1])}
          disabled={position === availableYears.length - 1} className="taxora-year-arrow">‹</button>
        <select value={year} aria-label={t('report.yearLabel')} onChange={event => changeYear(Number(event.target.value))}>
          {availableYears.map(option => <option value={option} key={option}>{option}</option>)}
        </select>
        <button type="button" aria-label={t('report.nextYear')} onClick={() => changeYear(availableYears[position - 1])}
          disabled={position <= 0} className="taxora-year-arrow">›</button>
      </div>
    </div>
    <HistoricalReportRequest onQueued={refreshJobs} canRequest={canRequestAkarnet}/>
    {jobError && <p className="taxora-request-error" role="alert">{jobError}</p>}
    <div className="taxora-report-table-scroll">
      <table className="taxora-report-table">
        <thead><tr>
          <th scope="col">{t('report.month')}</th>
          <th scope="col">{t('report.shifts')}</th>
          <th scope="col">{t('report.revenue')}</th>
          <th scope="col">{t('report.vat')}</th>
          <th scope="col">{t('report.status')}</th>
          <th scope="col">{t('report.documents')}</th>
        </tr></thead>
        <tbody>
          {visibleRows.length === 0 && <tr><td colSpan={6} className="taxora-empty-state">{t('report.noMonths')}</td></tr>}
          {visibleRows.map(row => <tr key={row.key}>
            <th scope="row">{row.label}</th>
            <td>{row.status.empty ? '0' : '–'}</td>
            <td>{row.status.empty ? (language === 'sv' ? '0 kr' : 'SEK 0') : '–'}</td>
            <td>{row.status.empty ? (language === 'sv' ? '0 kr' : 'SEK 0') : '–'}</td>
            <td><StatusChip status={row.status}/>{row.inQueue && row.status.completed && <span className="taxora-refresh-pending">{t('report.refreshPending')}</span>}</td>
            <td>
              <div className="taxora-report-actions">
                <button type="button" disabled title={t('report.downloadUnavailable')} aria-label={`${t('report.download')} ${row.label} (${t('report.previewUnavailable')})`}><MonthIcon name="download"/></button>
                <button type="button" disabled title={t('report.previewUnavailable')} aria-label={`${t('report.preview')} ${row.label} (${t('report.previewUnavailable')})`}><MonthIcon name="eye"/></button>
              </div>
            </td>
          </tr>)}
        </tbody>
      </table>
    </div>
    <div className="taxora-mobile-months" aria-label={t('report.mobileAria')}>
      {visibleRows.map(row => <article className="taxora-mobile-month" key={row.key}>
        <div className="taxora-mobile-month-top">
          <strong>{row.label}</strong>
          <StatusChip status={row.status}/>
        </div>
        <p>{row.status.empty ? t('report.shiftsNone') : row.status.completed ? t('report.readyNoDocument') : t('report.notVerified')}</p>
        {row.inQueue && row.status.completed && <p className="taxora-mobile-note">{t('report.oldPreserved')}</p>}
      </article>)}
    </div>
    {rows.length > 6 && <button type="button" className="taxora-show-months" onClick={() => setShowAll(value => !value)}>
      {showAll ? t('report.fewerMonths') : `${t('report.moreMonths')} (${rows.length})`} <span aria-hidden="true">›</span>
    </button>}
    <p className="taxora-report-hint">{t('report.hint')}</p>
  </section>;
}
