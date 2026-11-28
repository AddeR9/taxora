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
  return <div className="taxora-month-report">
    <div className="taxora-month-report-head">
      <div><h4>{name}</h4><p>{statement?.source === 'uber' ? 'Skattesammanfattning' : statement?.source === 'bolt' ? 'Månadssammanfattning' : fileName}</p></div>
      <span className={'taxora-chip ' + (statement && !unplaced ? 'taxora-chip-neutral' : 'taxora-chip-warning')}>{statement && !unplaced ? 'Tolkat' : 'Behöver åtgärdas'}</span>
      <button type="button" className="taxora-doc-more" aria-label={'Alternativ för ' + name} aria-expanded={menu} onClick={() => {setMenu(!menu);setConfirm(false);}}>⋮</button>
    </div>
    {statement ? <div className="taxora-month-metrics" style={{gridTemplateColumns:'repeat(2, minmax(0, 1fr))'}}>
      {rows.filter(([,v]) => v != null).map(([label,v]) => <span key={label}><small>{label}</small><strong>{money(v!)}</strong></span>)}
    </div> : <p>Rapporten kunde inte tolkas fullständigt. Originalet finns sparat.</p>}
    {!statement && onRetry && <button type="button" className="taxora-doc-primary" disabled={busy} onClick={onRetry}>{busy ? "Bearbetar …" : "Försök tolka igen"}</button>}
    {unplaced && statement && <p>Rapportperioden ligger utanför den tillgängliga månadsöversikten.</p>}
    {statement && <><p>Rapporterade belopp, inte slutbokförda eller avstämda.</p>
      {details && <div className="taxora-doc-menu"><span>Period: {statement.periodStart} – {statement.periodEnd}</span>
        {statement.tripCount != null && <span>Antal resor: {statement.tripCount}</span>}
        {statement.distanceKm != null && <span>Körsträcka under resa: {statement.distanceKm.toLocaleString('sv-SE')} km</span>}
        <span>Valuta: {statement.currency}</span></div>}</>}
    {menu && <div className="taxora-doc-menu">
      <a href={originalUrl} download>Ladda ned original</a>
      {statement && <button type="button" onClick={() => setDetails(!details)}>{details ? 'Dölj rapportdetaljer' : 'Visa rapportdetaljer'}</button>}
      {onRemove && !confirm && <button type="button" className="taxora-doc-remove" disabled={busy} onClick={() => setConfirm(true)}>Ta bort underlag</button>}
      {onRemove && confirm && <><span>Ta bort hela rapporten från aktiva underlag? Originalet bevaras.</span><button type="button" onClick={() => setConfirm(false)}>Avbryt</button><button type="button" className="taxora-doc-remove" disabled={busy} onClick={onRemove}>Bekräfta borttagning</button></>}
    </div>}
  </div>;
}
