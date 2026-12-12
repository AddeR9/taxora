import { useEffect, useRef, useState } from 'react';
import { isInstalled, requestInstall, subscribeInstall } from '@/features/push/pwaInstall';

export function InstallAppButton() {
  const [installed, setInstalled] = useState(isInstalled);
  const [busy, setBusy] = useState(false);
  const dialog = useRef<HTMLDialogElement>(null);
  useEffect(() => subscribeInstall(() => setInstalled(isInstalled())), []);
  if (installed) return null;
  const ios = /iPad|iPhone|iPod/.test(navigator.userAgent) ||
    (navigator.platform === 'MacIntel' && navigator.maxTouchPoints > 1);
  const mobile = ios || /Android/i.test(navigator.userAgent);
  const install = async () => {
    setBusy(true);
    try {
      if (await requestInstall() === 'unavailable') dialog.current?.showModal();
    } finally { setBusy(false); }
  };
  return <>
    <button type="button" className="portal-install" onClick={() => void install()} disabled={busy}>
      <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true"><path d="M12 3v12m-4-4 4 4 4-4M4 17v4h16v-4"/></svg>
      <span>Installera app</span>
    </button>
    <dialog ref={dialog} className="taxora-install-dialog" aria-labelledby="taxora-install-title">
      <h2 id="taxora-install-title">Installera Taxora</h2>
      {ios ? <p>Öppna Taxora i Safari. Tryck på Dela, välj Lägg till på hemskärmen och tryck på Lägg till.</p> :
        mobile ? <p>Öppna webbläsarens meny (⋮), välj Installera app eller Lägg till på startskärmen och bekräfta.</p> :
        <p>Öppna Chrome eller Edge och välj Installera Taxora i adressfältet eller webbläsarens meny, om alternativet finns.</p>}
      <p>Taxora får en egen ikon och öppnas direkt i portalen.</p>
      <button type="button" className="portal-install" onClick={() => dialog.current?.close()}>Stäng</button>
    </dialog>
  </>;
}
