import { useEffect, useRef, useState } from 'react';

export function ReportActionsMenu({ name, downloadUrl, onRemove, onEdit, busy, removalNote }: {
  name: string; downloadUrl?: string; onRemove?: () => void; onEdit?: () => void; busy?: boolean; removalNote?: string;
}) {
  const [open, setOpen] = useState(false);
  const root = useRef<HTMLDivElement>(null);
  const trigger = useRef<HTMLButtonElement>(null);
  const dialog = useRef<HTMLDialogElement>(null);
  useEffect(() => {
    if (!open) return;
    const outside = (e: PointerEvent) => { if (!root.current?.contains(e.target as Node)) setOpen(false); };
    const escape = (e: KeyboardEvent) => { if (e.key === 'Escape') { setOpen(false); trigger.current?.focus(); } };
    document.addEventListener('pointerdown', outside);
    document.addEventListener('keydown', escape);
    return () => { document.removeEventListener('pointerdown', outside); document.removeEventListener('keydown', escape); };
  }, [open]);
  const closeDialog = () => { dialog.current?.close(); trigger.current?.focus(); };
  return <div ref={root} className="taxora-report-menu-anchor">
    <button ref={trigger} type="button" className="taxora-doc-more taxora-report-menu-trigger" aria-label={'Alternativ för ' + name} aria-expanded={open} onClick={() => setOpen(v => !v)}>
      <svg width="20" height="20" viewBox="0 0 24 24" fill="currentColor" aria-hidden="true"><circle cx="12" cy="5" r="1.8"/><circle cx="12" cy="12" r="1.8"/><circle cx="12" cy="19" r="1.8"/></svg>
    </button>
    {open && <div className="taxora-report-menu-popover">
      {downloadUrl ? <a href={downloadUrl} download onClick={() => setOpen(false)}><svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M12 3v12m-5-5 5 5 5-5M4 17v4h16v-4"/></svg>Ladda ned underlag</a> : <span className="taxora-report-menu-note">Inget original tillgängligt</span>}
      {onEdit && <button type="button" disabled={busy} onClick={() => {setOpen(false); onEdit();}}><svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" aria-hidden="true"><path d="m14 5 5 5M4 20l5-1L20 8l-5-5L4 14z"/></svg>Korrigera uppgifter</button>}
      {onRemove ? <button type="button" className="taxora-report-menu-remove" disabled={busy} onClick={() => {setOpen(false); dialog.current?.showModal();}}>
        <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.8" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M4 7h16M9 7V4h6v3m3 0-1 14H7L6 7m4 4v6m4-6v6"/></svg>Ta bort underlag</button> : removalNote && <span className="taxora-report-menu-note">{removalNote}</span>}
    </div>}
    <dialog ref={dialog} className="taxora-report-remove-dialog" aria-label="Ta bort underlag" onClose={() => trigger.current?.focus()}>
      <h3>Ta bort underlag?</h3>
      <p>{name} tas bort från den här månaden. Originalet bevaras.</p>
      <div className="taxora-report-dialog-actions">
        <button type="button" className="taxora-report-dialog-cancel" autoFocus onClick={closeDialog}>Avbryt</button>
        <button type="button" className="taxora-report-dialog-confirm" disabled={busy || !onRemove} onClick={() => {closeDialog(); onRemove?.();}}>Ta bort</button>
      </div>
    </dialog>
  </div>;
}
