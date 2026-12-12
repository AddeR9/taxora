import { useEffect, useRef, useState } from 'react';
import { TaxoraIcon } from '@/shared/ui/TaxoraIcon';

export function ReportActionsMenu({ name, downloadUrl, onRemove, onEdit, onPaymentDetails, busy, removalNote }: {
  name: string; downloadUrl?: string; onRemove?: () => void; onEdit?: () => void; onPaymentDetails?: () => void; busy?: boolean; removalNote?: string;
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
      <TaxoraIcon name="more" size={20}/>
    </button>
    {open && <div className="taxora-report-menu-popover">
      {downloadUrl ? <a href={downloadUrl} download onClick={() => setOpen(false)}><TaxoraIcon name="download" size={18}/>Ladda ned underlag</a> : <span className="taxora-report-menu-note">Inget original tillgängligt</span>}
      {onEdit && <button type="button" disabled={busy} onClick={() => {setOpen(false); onEdit();}}><TaxoraIcon name="edit" size={18}/>Korrigera uppgifter</button>}
      {onPaymentDetails && <button type="button" disabled={busy} onClick={() => {setOpen(false); onPaymentDetails();}}><TaxoraIcon name="finance" size={18}/>Betalningsuppgifter</button>}
      {onRemove ? <button type="button" className="taxora-report-menu-remove" disabled={busy} onClick={() => {setOpen(false); dialog.current?.showModal();}}>
        <TaxoraIcon name="remove" size={18}/>Ta bort underlag</button> : removalNote && <span className="taxora-report-menu-note">{removalNote}</span>}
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
