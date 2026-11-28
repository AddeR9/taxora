import { useState } from 'react';

export type IncomeStatement = {
  source: 'uber' | 'bolt'; periodStart: string; periodEnd: string; currency: string;
  grossFare: number; tips: number | null; incentives: number | null; otherIncome: number | null;
  platformFee: number; reportedVat: number; reportedPlatformVat: number | null;
  tripCount: number | null; distanceKm: number | null; parserVersion: string;
  reportedFareTotal?: number | null;
};

export function readIncome(json?: string | null): IncomeStatement | null {
  if (!json) return null;
  try {
    const value = JSON.parse(json) as IncomeStatement;
    return value && (value.source === 'uber' || value.source === 'bolt') &&
      typeof value.grossFare === 'number' && typeof value.platformFee === 'number' &&
      typeof value.reportedVat === 'number' ? value : null;
  } catch { return null; }
}

export function IncomeStatementCard({ json, fileName, originalUrl, busy, onRemove, onRetry, unplaced = false }: {
  json?: string | null; fileName: string; originalUrl: string; busy?: boolean;
  onRemove?: () => void; onRetry?: () => void; unplaced?: boolean;
}) {
  const [menu, setMenu] = useState(false);
  const [confirm, setConfirm] = useState(false);
  const [details, setDetails] = useState(false);
  const statement = readIncome(json);
  const name = statement?.source === 'uber' ? 'Uber' : statement?.source === 'bolt' ? 'Bolt' : 'Intäktsrapport';
  const money = (n: number) => n.toLocaleString('sv-SE', { minimumFractionDigits: 2, maximumFractionDigits: 2 }) + ' kr';
  const rows: [string, number | null | undefined][] = statement ? [
    ['Inkört', statement.grossFare], ['Dricks', statement.tips], ['Bonusar och incitament', statement.incentives],
    ['Övriga intäkter', statement.otherIncome], ['Serviceavgifter', statement.platformFee],
    ['Rapporterad moms', statement.reportedVat], ['Rapporterad moms på serviceavgift', statement.reportedPlatformVat]
  ] : [];
  return <div className="taxora-month-report taxora-compact-report">
    <div className="taxora-compact-report-row">
      <button type="button" className="taxora-report-summary" aria-expanded={details} onClick={() => setDetails(!details)}>
        <span className="taxora-report-name"><strong>{name}</strong><small>{statement?.source === 'uber' ? 'Skattesammanfattning' : statement?.source === 'bolt' ? 'Månadssammanfattning' : fileName}</small></span>
        {statement && <strong className="taxora-report-amount">{money(statement.grossFare)}</strong>}
        {(!statement || unplaced) && <span className="taxora-chip taxora-chip-warning">Behöver åtgärdas</span>}
        <svg className={details ? 'taxora-month-chevron is-open' : 'taxora-month-chevron'} width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" aria-hidden="true"><path d="m6 9 6 6 6-6"/></svg>
      </button>
      <button type="button" className="taxora-doc-more" aria-label={'Alternativ för ' + name} aria-expanded={menu} onClick={() => {setMenu(!menu);setConfirm(false);}}>⋮</button>
    </div>
    {!statement && <p className="taxora-doc-empty">Rapporten kunde inte tolkas fullständigt. Originalet finns sparat.</p>}
    {!statement && onRetry && <button type="button" className="taxora-doc-primary" disabled={busy} onClick={onRetry}>{busy ? "Bearbetar …" : "Försök tolka igen"}</button>}
    {unplaced && statement && <p className="taxora-doc-empty">Rapportperioden ligger utanför den tillgängliga månadsöversikten.</p>}
    {details && <div className="taxora-report-expanded">
      {statement ? <>
        <div className="taxora-month-metrics" style={{gridTemplateColumns:'repeat(2, minmax(0, 1fr))'}}>
          {rows.filter(([,v]) => v != null).map(([label,v]) => <span key={label}><small>{label}</small><strong>{money(v!)}</strong></span>)}
        </div>
        <small>Period: {statement.periodStart} – {statement.periodEnd}</small>
        {statement.tripCount != null && <small>Antal resor: {statement.tripCount}</small>}
        {statement.distanceKm != null && <small>Körsträcka under resa: {statement.distanceKm.toLocaleString('sv-SE')} km</small>}
        <small>Rapporterade belopp, inte slutbokförda eller avstämda.</small>
      </> : <small>{fileName}</small>}
      <a href={originalUrl} download>Ladda ned original</a>
    </div>}
    {menu && <div className="taxora-doc-menu">
      <a href={originalUrl} download>Ladda ned original</a>
      {onRemove && !confirm && <button type="button" className="taxora-doc-remove" disabled={busy} onClick={() => setConfirm(true)}>Ta bort underlag</button>}
      {onRemove && confirm && <><span>Ta bort hela rapporten från aktiva underlag? Originalet bevaras.</span><button type="button" onClick={() => setConfirm(false)}>Avbryt</button><button type="button" className="taxora-doc-remove" disabled={busy} onClick={onRemove}>Bekräfta borttagning</button></>}
    </div>}
  </div>;
}
