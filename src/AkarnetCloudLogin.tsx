import { useEffect, useRef, useState } from 'react';
import type { KeyboardEvent, MouseEvent } from 'react';
import { cloudLoginAction, cloudLoginClose, cloudLoginFinish, cloudLoginScreen } from './connectionApi';
import './akarnet-cloud-login.css';

type Props = {
  sessionId: string;
  onConnected: () => Promise<void>;
  onClose: () => void;
};

export function AkarnetCloudLogin({ sessionId, onConnected, onClose }: Props) {
  const [screen, setScreen] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [status, setStatus] = useState('Logga in i Åkarnet-fönstret nedan.');
  const [error, setError] = useState('');
  const screenRef = useRef<HTMLDivElement>(null);
  const urlRef = useRef<string | null>(null);
  const queue = useRef<Promise<void>>(Promise.resolve());

  useEffect(() => {
    let active = true;
    let loading = false;
    let failedPermanently = false;
    let consecutiveFailures = 0;
    const refresh = async () => {
      if (loading || !active || failedPermanently || document.visibilityState !== 'visible') return;
      loading = true;
      try {
        const blob = await cloudLoginScreen(sessionId);
        if (!active) return;
        const url = URL.createObjectURL(blob);
        if (urlRef.current) URL.revokeObjectURL(urlRef.current);
        urlRef.current = url;
        setScreen(url);
        consecutiveFailures = 0;
        setError('');
      } catch (error) {
        const status = (error as Error & { httpStatus?: number })?.httpStatus;
        if (status === 404 || status === 409 || status === 403) failedPermanently = true;
        else consecutiveFailures++;
        // A screenshot can fail during a legitimate IdP redirect; retry rather
        // than permanently closing the UI on one transient navigation error.
        if (active && (failedPermanently || consecutiveFailures >= 3))
          setError(error instanceof Error
            ? error.message : 'Åkarnet-fönstret kunde inte visas.');
      } finally { loading = false; }
    };
    void refresh();
    const timer = window.setInterval(() => { void refresh(); }, 1400);
    return () => {
      active = false;
      window.clearInterval(timer);
      if (urlRef.current) URL.revokeObjectURL(urlRef.current);
      urlRef.current = null;
      void cloudLoginClose(sessionId).catch(() => {});
    };
  }, [sessionId]);

  const enqueue = (action: Parameters<typeof cloudLoginAction>[1]) => {
    setError('');
    queue.current = queue.current.then(() => cloudLoginAction(sessionId, action)).catch(() => {
      setError('Åkarnet tog inte emot kommandot. Försök igen eller återanslut.');
    });
  };

  const click = (event: MouseEvent<HTMLDivElement>) => {
    const rect = event.currentTarget.getBoundingClientRect();
    const x = Math.max(0, Math.min(1279, Math.floor((event.clientX - rect.left) * 1280 / rect.width)));
    const y = Math.max(0, Math.min(719, Math.floor((event.clientY - rect.top) * 720 / rect.height)));
    enqueue({ kind: 'click', x, y });
    screenRef.current?.focus();
  };

  const press = (event: KeyboardEvent<HTMLDivElement>) => {
    if (event.ctrlKey || event.metaKey || event.altKey) return;
    const navigation = new Set(['Tab', 'Enter', 'Backspace', 'Delete', 'Escape',
      'ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight', ' ']);
    if (event.key.length === 1 && event.key !== ' ') {
      event.preventDefault();
      enqueue({ kind: 'type', text: event.key });
    } else if (navigation.has(event.key)) {
      event.preventDefault();
      enqueue({ kind: 'key', key: event.key === ' ' ? 'Space' : event.key });
    }
  };

  const complete = async () => {
    setBusy(true); setError('');
    try {
      await queue.current;
      const result = await cloudLoginFinish(sessionId);
      if (result.status === 'connected') {
        setStatus('Åkarnet-kontot är verifierat.');
        await onConnected();
        onClose();
      } else {
        setStatus('Logga in på Åkarnet först och försök igen.');
      }
    } catch {
      setError('Kunde inte verifiera Åkarnet. Kontrollera att rätt konto är inloggat.');
    } finally { setBusy(false); }
  };

  return <div className="akarnet-cloud-overlay" role="presentation">
    <section className="akarnet-cloud-dialog" role="dialog" aria-modal="true"
      aria-labelledby="akarnet-cloud-title">
      <header className="akarnet-cloud-header">
        <div>
          <h2 id="akarnet-cloud-title">Anslut Åkarnet</h2>
          <p>En skyddad webbläsarsession. Taxora visar Åkarnets egen webbplats.</p>
        </div>
        <button type="button" className="akarnet-cloud-close" onClick={onClose}
          aria-label="Stäng Åkarnet-fönstret">Stäng</button>
      </header>
      <p role="status" className="akarnet-cloud-status">{status}</p>
      <p className="akarnet-cloud-hint">Stagingtest: använd bara ett konto du själv har rätt att testa.
        Browser-isoleringen och den automatiska rapporthämtningen är ännu inte godkända för kunddrift.</p>
      <div className="akarnet-cloud-browser" tabIndex={0} ref={screenRef}
        onClick={click} onKeyDown={press}
        onPaste={e => {
          const value = e.clipboardData.getData('text');
          if (!value || value.length > 256) return;
          e.preventDefault();
          enqueue({ kind: 'type', text: value });
        }}
        role="application" aria-label="Åkarnets webbläsare. Klicka och använd tangentbordet för inloggning.">
        {screen ? <img src={screen} alt="Åkarnets aktuella webbläsarfönster" draggable={false}/>
          : <p className="akarnet-cloud-loading">Öppnar Åkarnet …</p>}
      </div>
      <p className="akarnet-cloud-hint">Klicka på fönstret för att placera markören. Skriv därefter direkt med tangentbordet.
        Stäng inte fönstret förrän du är inloggad.</p>
      {error && <p role="alert" className="akarnet-cloud-error">{error}</p>}
      <footer className="akarnet-cloud-footer">
        <button type="button" className="portal-minor-action" onClick={onClose}>Avbryt</button>
        <button type="button" className="portal-minor-action akarnet-cloud-confirm"
          disabled={busy} onClick={() => { void complete(); }}>
          {busy ? 'Verifierar …' : 'Jag har loggat in'}
        </button>
      </footer>
    </section>
  </div>;
}
