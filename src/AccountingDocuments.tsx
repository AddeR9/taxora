import { useRef, useState } from 'react';
import type { DragEvent } from 'react';

export type DocumentKind = 'receipt' | 'invoice' | 'other';
export type DraftDocument = { id: string; file: File; month: string; kind: DocumentKind };
export const kindLabels: Record<DocumentKind, string> = { receipt: 'Kvitto', invoice: 'Faktura', other: 'Övrigt' };
export const monthLabel = (key: string) => {
  const [year, month] = key.split('-').map(Number);
  const label = new Intl.DateTimeFormat('sv-SE', { month: 'long', year: 'numeric', timeZone: 'UTC' }).format(new Date(Date.UTC(year, month - 1, 1)));
  return label.charAt(0).toUpperCase() + label.slice(1);
};
const supported = /\.(pdf|jpe?g|png|webp|heic|heif|xlsx?|csv)$/i;

export function DocumentUpload({ documents, onAdd, onUpdate, onRemove, months }: {
  documents: DraftDocument[];
  onAdd: (files: File[]) => void;
  onUpdate: (id: string, changes: Partial<Pick<DraftDocument, 'month' | 'kind'>>) => void;
  onRemove: (id: string) => void;
  months: string[];
}) {
  const fileInput = useRef<HTMLInputElement>(null);
  const cameraInput = useRef<HTMLInputElement>(null);
  const [dragging, setDragging] = useState(false);
  const [notice, setNotice] = useState('');
  const unassigned = documents.filter(doc => !doc.month);
  const grouped = months.map(month => ({ month, count: documents.filter(doc => doc.month === month).length })).filter(group => group.count > 0);
  const add = (files: FileList | null) => {
    if (!files?.length) return;
    const all = Array.from(files);
    const accepted = all.filter(file => supported.test(file.name) && file.size > 0 && file.size <= 25 * 1024 * 1024);
    onAdd(accepted);
    setNotice(accepted.length + ' filer valda.' + (all.length > accepted.length ? ' ' + (all.length - accepted.length) + ' filer stöds inte, är tomma eller överstiger 25 MB.' : ''));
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
      <span>Taxora kommer att läsa och sortera dokumenten till rätt månad.</span>
      <input ref={fileInput} type="file" hidden multiple accept=".pdf,.jpg,.jpeg,.png,.webp,.heic,.heif,.xls,.xlsx,.csv" onChange={event => { add(event.target.files); event.target.value = ''; }} />
      <input ref={cameraInput} type="file" hidden accept="image/*" capture="environment" onChange={event => { add(event.target.files); event.target.value = ''; }} />
      <button type="button" className="taxora-doc-primary" onClick={() => fileInput.current?.click()}>＋ Välj filer</button>
      <button type="button" className="taxora-doc-link" onClick={() => cameraInput.current?.click()}>Fotografera kvitto</button>
      <small>PDF, bilder och Excel · Flera filer samtidigt · Max 25 MB per fil</small>
    </div>
    <p className="taxora-doc-preview-note"><strong>Förhandsvisning:</strong> Filerna stannar i den här vyn och försvinner vid omladdning. AI-tolkning, lagring och automatisk delning med din byrå är ännu inte aktiverade.</p>
    {notice && <p role="status" className="taxora-doc-notice">{notice}</p>}
    {grouped.length > 0 && <div className="taxora-doc-feedback"><strong>Placerade underlag (lokalt)</strong>{grouped.map(group => <div key={group.month}><span>{monthLabel(group.month)}</span><strong>{group.count} st</strong></div>)}</div>}
    {unassigned.length > 0 && <div className="taxora-doc-review">
      <h3>{unassigned.length} underlag behöver din hjälp</h3><p>Välj månad och dokumenttyp manuellt i denna förhandsvisning.</p>
      {unassigned.map(doc => <div key={doc.id} className="taxora-doc-review-row">
        <strong className="taxora-doc-filename">{doc.file.name}</strong>
        <label>Dokumenttyp<select value={doc.kind} onChange={e => onUpdate(doc.id, { kind: e.target.value as DocumentKind })}>{Object.entries(kindLabels).map(([key,label]) => <option value={key} key={key}>{label}</option>)}</select></label>
        <label>Månad<select value="" onChange={e => onUpdate(doc.id, { month: e.target.value })}><option value="">Välj månad</option>{months.map(month => <option value={month} key={month}>{monthLabel(month)}</option>)}</select></label>
        <button type="button" className="taxora-doc-link taxora-doc-remove" onClick={() => onRemove(doc.id)}>Ta bort</button>
      </div>)}
    </div>}
  </section>;
}

function DocumentFileLink({ file, download }: { file: File; download?: boolean }) {
  const click = () => {
    const url = URL.createObjectURL(file);
    const link = document.createElement('a');
    link.href = url;
    if (download || !/\.(pdf|png|jpe?g|webp)$/i.test(file.name)) link.download = file.name;
    else { link.target = '_blank'; link.rel = 'noopener noreferrer'; }
    document.body.appendChild(link); link.click(); link.remove();
    window.setTimeout(() => URL.revokeObjectURL(url), 60000);
  };
  return <button type="button" onClick={click}>{download ? 'Ladda ned' : 'Visa original'}</button>;
}

export function MonthlyDocuments({ documents, months, onUpdate, onRemove }: {
  documents: DraftDocument[]; months: string[];
  onUpdate: (id: string, changes: Partial<Pick<DraftDocument, 'month' | 'kind'>>) => void;
  onRemove: (id: string) => void;
}) {
  const [filter, setFilter] = useState<'all' | DocumentKind>('all');
  const [menu, setMenu] = useState<string | null>(null);
  const [editing, setEditing] = useState<string | null>(null);
  const [confirm, setConfirm] = useState<string | null>(null);
  const visible = documents.filter(doc => filter === 'all' || doc.kind === filter);
  return <div className="taxora-month-documents">
    <h3>Övriga bokföringsunderlag</h3>
    <div className="taxora-doc-filters" aria-label="Filtrera dokument">
      {([['all','Alla'],['receipt','Kvitton'],['invoice','Fakturor'],['other','Övrigt']] as const).map(([key,label]) => <button type="button" key={key} aria-pressed={filter === key} onClick={() => setFilter(key)}>{label}</button>)}
    </div>
    {visible.length === 0 && <p className="taxora-doc-empty">{documents.length ? 'Inga underlag av den valda typen.' : 'Inga övriga underlag i förhandsvisningen. Lägg till filer ovan.'}</p>}
    {visible.map(doc => <div className="taxora-doc-list-item" key={doc.id}>
      <div className="taxora-doc-row"><svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" aria-hidden="true"><path d="M6 3h8l4 4v14H6zM14 3v5h4M9 13h6m-6 4h6"/></svg>
        <div className="taxora-doc-file"><strong className="taxora-doc-filename">{doc.file.name}</strong><small>{kindLabels[doc.kind]} · Ej analyserat</small></div>
        <button className="taxora-doc-more" type="button" aria-label={'Alternativ för ' + doc.file.name} aria-expanded={menu === doc.id} onClick={() => { setMenu(menu === doc.id ? null : doc.id); setEditing(null); setConfirm(null); }}>⋮</button>
      </div>
      {menu === doc.id && <div className="taxora-doc-menu">
        <DocumentFileLink file={doc.file}/><DocumentFileLink file={doc.file} download/>
        <button type="button" onClick={() => setEditing(editing === doc.id ? null : doc.id)}>Korrigera uppgifter / flytta månad</button>
        <button type="button" className="taxora-doc-remove" onClick={() => setConfirm(doc.id)}>Ta bort underlag</button>
        {editing === doc.id && <div className="taxora-doc-edit">
          <label>Dokumenttyp<select value={doc.kind} onChange={e => onUpdate(doc.id, { kind: e.target.value as DocumentKind })}>{Object.entries(kindLabels).map(([key,label]) => <option key={key} value={key}>{label}</option>)}</select></label>
          <label>Flytta till månad<select value={doc.month} onChange={e => onUpdate(doc.id, { month: e.target.value })}><option value="">Behöver granskas</option>{months.map(month => <option key={month} value={month}>{monthLabel(month)}</option>)}</select></label>
        </div>}
        {confirm === doc.id && <div className="taxora-doc-edit"><span>Ta bort den lokalt valda filen?</span><button type="button" onClick={() => setConfirm(null)}>Avbryt</button><button type="button" className="taxora-doc-remove" onClick={() => { onRemove(doc.id); setConfirm(null); setMenu(null); }}>Bekräfta borttagning</button></div>}
      </div>}
    </div>)}
  </div>;
}
