import { useRef, useState } from 'react';
import type { DragEvent } from 'react';
import { IncomeStatementCard } from './IncomeStatementCard';

export type DocumentKind = 'receipt' | 'invoice' | 'other';
export type DraftDocument = { id: string; fileName: string; month: string; kind: DocumentKind; analysisState: string; status: string; supplier?: string | null; documentDate?: string | null; grossAmount?: number | null; vatAmount?: number | null; currency?: string | null; incomeStatementJson?: string | null };
export const kindLabels: Record<DocumentKind, string> = { receipt: 'Kvitto', invoice: 'Faktura', other: 'Övrigt' };
export const monthLabel = (key: string) => {
  const [year, month] = key.split('-').map(Number);
  const label = new Intl.DateTimeFormat('sv-SE', { month: 'long', year: 'numeric', timeZone: 'UTC' }).format(new Date(Date.UTC(year, month - 1, 1)));
  return label.charAt(0).toUpperCase() + label.slice(1);
};
const supported = /\.(pdf|jpe?g|png|webp|xls|xlsx)$/i;
export const isIncomeDocument = (doc: DraftDocument) => doc.analysisState === 'income_review' || !!doc.incomeStatementJson;
const manualReport = (doc: DraftDocument) => doc.analysisState === "manual_akarnet";

export function DocumentUpload({ documents, onAdd, onUpdate, onRemove, onRetry, months, busy, error, uploadNotice, onReload }: {
  documents: DraftDocument[];
  onAdd: (files: File[]) => void;
  busy: boolean; error: string; uploadNotice: string; onReload: () => void;
  onUpdate: (id: string, changes: Partial<Pick<DraftDocument, 'month' | 'kind'>>) => void;
  onRemove: (id: string) => void;
  onRetry: (id: string) => void;
  months: string[];
}) {
  const fileInput = useRef<HTMLInputElement>(null);
  const cameraInput = useRef<HTMLInputElement>(null);
  const [dragging, setDragging] = useState(false);
  const [notice, setNotice] = useState('');
  const processing = documents.filter(doc => doc.analysisState === 'queued' || doc.analysisState === 'processing');
  const unassigned = documents.filter(doc => !doc.month && !isIncomeDocument(doc) && !manualReport(doc) && !processing.some(p => p.id === doc.id));
  const unassignedIncome = documents.filter(doc => isIncomeDocument(doc) && (!doc.month || !months.includes(doc.month)));
  const unassignedReports = documents.filter(doc => manualReport(doc) && (!doc.month || !months.includes(doc.month)));
  const grouped = months.map(month => ({ month, count: documents.filter(doc => doc.month === month).length })).filter(group => group.count > 0);
  const add = (files: FileList | null) => {
    if (busy || !files?.length) return;
    const all = Array.from(files);
    const accepted = all.filter(file => supported.test(file.name) && file.size > 0 && file.size <= 25 * 1024 * 1024);
    const rejected = all.filter(file => !accepted.includes(file));
    setNotice(rejected.map(file => file.name + ': filen stöds inte, är tom eller överstiger 25 MB.').join(' · '));
    if (accepted.length) onAdd(accepted);
  };
  const drop = (event: DragEvent<HTMLDivElement>) => {
    event.preventDefault(); setDragging(false); add(event.dataTransfer.files);
  };
  return <section className="taxora-doc-upload" aria-labelledby="taxora-doc-title">
    <h2 id="taxora-doc-title">Bokföringsunderlag</h2>
    <p>Samla företagets kvitton, fakturor och månadsrapporter på ett ställe.</p>
    <div className={'taxora-drop-area' + (dragging ? ' is-dragging' : '')}
      onDragOver={event => { event.preventDefault(); setDragging(true); }}
      onDragLeave={event => { if (!event.currentTarget.contains(event.relatedTarget as Node | null)) setDragging(false); }}
      onDrop={drop}>
      <svg width="34" height="34" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M7 17H6a4 4 0 0 1-.8-7.9A6.5 6.5 0 0 1 17.8 8 4.5 4.5 0 0 1 18 17h-1M12 20V10m-4 4 4-4 4 4"/></svg>
      <strong>Dra och släpp dina underlag här</strong>
      <span>Ladda upp dina intäktsrapporter, kvitton och fakturor. Taxora hjälper dig att sortera dem.</span>
      <input ref={fileInput} type="file" hidden multiple accept=".pdf,.jpg,.jpeg,.png,.webp,.xls,.xlsx" onChange={event => { add(event.target.files); event.target.value = ''; }} />
      <input ref={cameraInput} type="file" hidden accept="image/*" capture="environment" onChange={event => { add(event.target.files); event.target.value = ''; }} />
      <button type="button" className="taxora-doc-primary" disabled={busy} onClick={() => fileInput.current?.click()}>＋ Välj filer</button>
      <button type="button" className="taxora-doc-link" disabled={busy} onClick={() => cameraInput.current?.click()}>Fotografera kvitto</button>
      <small>PDF, bilder och Excel (Åkarnet) · Max 25 MB per fil</small>
    </div>
    <p className="taxora-doc-preview-note">Dina underlag sparas. Om du har en ansluten redovisningsbyrå delas de även med byrån.</p>
    {busy && <p role="status">Bearbetar underlag …</p>}
    {error && <div role="alert" className="taxora-doc-message taxora-doc-message-error"><strong>Något behöver åtgärdas</strong><span>{error}</span><button type="button" className="taxora-doc-link" disabled={busy} onClick={onReload}>Försök igen</button></div>}
    {notice && <p role="alert" className="taxora-doc-notice">{notice}</p>}
    {!busy && uploadNotice && <div role="status" className="taxora-doc-message"><strong>Uppladdning</strong><span>{uploadNotice}</span></div>}
    {unassignedIncome.length > 0 && <div className="taxora-doc-review"><h3>Intäktsunderlag som behöver åtgärdas</h3>{unassignedIncome.map(doc => <IncomeStatementCard key={doc.id} json={doc.incomeStatementJson} fileName={doc.fileName} originalUrl={'/api/accounting-documents/' + encodeURIComponent(doc.id) + '/original'} busy={busy} onRetry={doc.status === 'needs_review' ? () => onRetry(doc.id) : undefined} onRemove={doc.status === 'needs_review' ? () => onRemove(doc.id) : undefined} unplaced />)}</div>}
    {unassignedReports.length > 0 && <div className="taxora-doc-review"><h3>Uppladdade Åkarnet-rapporter</h3>{unassignedReports.map(doc => <ManualReportRow key={doc.id} doc={doc} busy={busy} onRemove={onRemove}/>)}</div>}
    {grouped.length > 0 && <div className="taxora-doc-feedback"><strong>Placerade underlag</strong>{grouped.map(group => <div key={group.month}><span>{monthLabel(group.month)}</span><strong>{group.count} st</strong></div>)}</div>}
    {processing.length > 0 && <div className="taxora-doc-feedback" role="status"><strong>{processing.length} underlag sorteras</strong><p>Du kan lämna sidan. Vi placerar underlagen när de är klara.</p></div>}
    {unassigned.length > 0 && <div className="taxora-doc-review">
      <h3>{unassigned.length} underlag behöver din hjälp</h3><p>Komplettera bara de uppgifter som inte kunde identifieras.</p>
      {unassigned.map(doc => <div key={doc.id} className="taxora-doc-review-row">
        <strong className="taxora-doc-filename">{doc.fileName}</strong><small>{doc.analysisState === "failed" ? "Vi kunde inte läsa underlaget" : doc.analysisState === "manual" ? "Uppgifter behöver kompletteras" : "Datum eller dokumenttyp behöver kontrolleras"}</small>
        <label>Dokumenttyp<select disabled={busy} value={doc.kind} onChange={e => onUpdate(doc.id, { kind: e.target.value as DocumentKind })}>{Object.entries(kindLabels).map(([key,label]) => <option value={key} key={key}>{label}</option>)}</select></label>
        <label>Månad<select disabled={busy} value="" onChange={e => onUpdate(doc.id, { month: e.target.value })}><option value="">Välj månad</option>{months.map(month => <option value={month} key={month}>{monthLabel(month)}</option>)}</select></label>
        <button type="button" className="taxora-doc-link taxora-doc-remove" disabled={busy} onClick={() => onRemove(doc.id)}>Ta bort</button>
      </div>)}
    </div>}
  </section>;
}

function DocumentFileLink({ id }: { id: string }) {
  return <a href={'/api/accounting-documents/' + encodeURIComponent(id) + '/original'} download>Ladda ned original</a>;
}

function ManualReportRow({ doc, busy, onRemove }: { doc: DraftDocument; busy: boolean; onRemove: (id: string) => void }) {
  const [confirm, setConfirm] = useState(false);
  return <div className="taxora-doc-list-item">
    <div className="taxora-doc-file"><strong className="taxora-doc-filename">{doc.fileName}</strong>
      <small>Åkarnet · Uppladdad rapport</small>
      <small>{doc.month ? monthLabel(doc.month) + ' (preliminär period)' : 'Rapportperiod kunde inte fastställas'}</small>
      <small>Rapporten behöver kontrolleras innan den räknas med i bokföringen.</small>
    </div>
    <div className="taxora-doc-menu"><DocumentFileLink id={doc.id}/>
      {confirm ? <><span>Ta bort från aktiva underlag? Originalet bevaras.</span><button type="button" disabled={busy} onClick={() => setConfirm(false)}>Avbryt</button><button type="button" className="taxora-doc-remove" disabled={busy} onClick={() => onRemove(doc.id)}>Bekräfta borttagning</button></> :
      <button type="button" className="taxora-doc-remove" disabled={busy} onClick={() => setConfirm(true)}>Ta bort underlag</button>}
    </div>
  </div>;
}

export function MonthlyDocuments({ documents, months, onUpdate, onRemove, busy }: {
  documents: DraftDocument[]; months: string[]; busy: boolean;
  onUpdate: (id: string, changes: Partial<Pick<DraftDocument, 'month' | 'kind'>>) => void;
  onRemove: (id: string) => void;
}) {
  const [filter, setFilter] = useState<'all' | DocumentKind>('all');
  const [menu, setMenu] = useState<string | null>(null);
  const [editing, setEditing] = useState<string | null>(null);
  const [confirm, setConfirm] = useState<string | null>(null);
  const visible = documents.filter(doc => !isIncomeDocument(doc) && !manualReport(doc) && (filter === 'all' || doc.kind === filter));
  const uploadedReports = documents.filter(manualReport);
  return <div className="taxora-month-documents">
    {uploadedReports.length > 0 && <><h3>Uppladdade Åkarnet-rapporter</h3>{uploadedReports.map(doc => <ManualReportRow key={doc.id} doc={doc} busy={busy} onRemove={onRemove}/>)}</>}
    <h3>Övriga bokföringsunderlag</h3>
    <div className="taxora-doc-filters" aria-label="Filtrera dokument">
      {([['all','Alla'],['receipt','Kvitton'],['invoice','Fakturor'],['other','Övrigt']] as const).map(([key,label]) => <button type="button" key={key} aria-pressed={filter === key} onClick={() => setFilter(key)}>{label}</button>)}
    </div>
    {visible.length === 0 && <p className="taxora-doc-empty">{documents.length ? 'Inga underlag av den valda typen.' : 'Inga övriga underlag. Lägg till filer ovan.'}</p>}
    {visible.map(doc => <div className="taxora-doc-list-item" key={doc.id}>
      <div className="taxora-doc-row"><svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" aria-hidden="true"><path d="M6 3h8l4 4v14H6zM14 3v5h4M9 13h6m-6 4h6"/></svg>
        <div className="taxora-doc-file"><strong className="taxora-doc-filename">{doc.supplier || doc.fileName}</strong><small>{doc.documentDate || ""} {kindLabels[doc.kind]}</small>{doc.grossAmount != null && <small>{doc.grossAmount.toLocaleString("sv-SE")} {doc.currency || ""}</small>}</div>
        <button className="taxora-doc-more" type="button" aria-label={'Alternativ för ' + doc.fileName} aria-expanded={menu === doc.id} onClick={() => { setMenu(menu === doc.id ? null : doc.id); setEditing(null); setConfirm(null); }}>⋮</button>
      </div>
      {menu === doc.id && <div className="taxora-doc-menu">
        <DocumentFileLink id={doc.id}/>
        {doc.status !== "reviewed" && <button type="button" onClick={() => setEditing(editing === doc.id ? null : doc.id)}>Korrigera uppgifter / flytta månad</button>}
        {doc.status !== "reviewed" && <button type="button" className="taxora-doc-remove" onClick={() => setConfirm(doc.id)}>Ta bort underlag</button>}
        {doc.status === "reviewed" && <small>Kontakta din byrå om underlaget behöver ändras.</small>}
        {doc.status !== "reviewed" && editing === doc.id && <div className="taxora-doc-edit">
          <label>Dokumenttyp<select value={doc.kind} onChange={e => onUpdate(doc.id, { kind: e.target.value as DocumentKind })}>{Object.entries(kindLabels).map(([key,label]) => <option key={key} value={key}>{label}</option>)}</select></label>
          <label>Flytta till månad<select disabled={busy} value={doc.month} onChange={e => onUpdate(doc.id, { month: e.target.value })}><option value="">Behöver granskas</option>{months.map(month => <option key={month} value={month}>{monthLabel(month)}</option>)}</select></label>
        </div>}
        {doc.status !== "reviewed" && confirm === doc.id && <div className="taxora-doc-edit"><span>Ta bort underlaget från den aktiva listan? Originalet bevaras.</span><button type="button" onClick={() => setConfirm(null)}>Avbryt</button><button type="button" className="taxora-doc-remove" disabled={busy} onClick={() => { onRemove(doc.id); setConfirm(null); setMenu(null); }}>Bekräfta borttagning</button></div>}
      </div>}
    </div>)}
  </div>;
}
