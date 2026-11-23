import { useEffect, useRef, useState } from 'react';
import type { KeyboardEvent, MouseEvent, TouchEvent } from 'react';
import { cloudLoginAction, cloudLoginClose, cloudLoginFinish, cloudLoginScreen } from './connectionApi';
import './akarnet-cloud-login.css';

type Props = {
  sessionId: string;
  device: 'desktop' | 'mobile';
  onConnected: () => Promise<void>;
  onClose: () => void;
};

export function AkarnetCloudLogin({ sessionId, device, onConnected, onClose }: Props) {
  const mobile = device === 'mobile';
  const [screen, setScreen] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [status, setStatus] = useState('Logga in i Åkarnet-fönstret nedan.');
  const [error, setError] = useState('');
  const browserRef = useRef<HTMLDivElement>(null);
  const imageRef = useRef<HTMLImageElement>(null);
  const keyboardRef = useRef<HTMLInputElement>(null);
  const touchStart = useRef<number | null>(null);
  const suppressClickUntil = useRef(0);
  const urlRef = useRef<string | null>(null);
  const queue = useRef<Promise<void>>(Promise.resolve());

  useEffect(() => {
    let active = true;
    let loading = false;
    let stopped = false;
    let consecutiveFailures = 0;
    const refresh = async () => {
      if (loading || !active || stopped || document.visibilityState !== 'visible') return;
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
      } catch (failure) {
        const code = (failure as Error & { httpStatus?: number })?.httpStatus;
        if (code === 404 || code === 409 || code === 403) stopped = true;
        else consecutiveFailures++;
        if (active && (stopped || consecutiveFailures >= 3))
          setError(failure instanceof Error ? failure.message
            : 'Åkarnet-fönstret kunde inte visas.');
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
    // Keystrokes and clicks must stay in order, including a click that focuses
    // the remote field before the local mobile keyboard starts sending text.
    queue.current = queue.current.then(() => cloudLoginAction(sessionId, action)).catch(() => {
      setError('Åkarnet tog inte emot kommandot. Försök igen eller återanslut.');
    });
  };

  const click = (event: MouseEvent<HTMLDivElement>) => {
    if (Date.now() < suppressClickUntil.current) return;
    const bounds = imageRef.current?.getBoundingClientRect();
    if (!bounds || !bounds.width || !bounds.height) return;
    const width = mobile ? 390 : 1280;
    const height = mobile ? 844 : 720;
    const x = Math.max(0, Math.min(width - 1,
      Math.floor((event.clientX - bounds.left) * width / bounds.width)));
    const y = Math.max(0, Math.min(height - 1,
      Math.floor((event.clientY - bounds.top) * height / bounds.height)));
    enqueue({ kind: 'click', x, y });
    if (mobile) {
      // Focusing an actual input inside the user's tap handler (not after an
      // await) is required for iOS/Android to show the native keyboard.
      keyboardRef.current?.focus({ preventScroll: true });
    } else {
      browserRef.current?.focus();
    }
  };

  const desktopKey = (event: KeyboardEvent<HTMLDivElement>) => {
    if (mobile || event.ctrlKey || event.metaKey || event.altKey) return;
    const special = new Set(['Tab', 'Enter', 'Backspace', 'Delete', 'Escape',
      'ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight', ' ']);
    if (event.key.length === 1 && event.key !== ' ') {
      event.preventDefault();
      enqueue({ kind: 'type', text: event.key });
    } else if (special.has(event.key)) {
      event.preventDefault();
      enqueue({ kind: 'key', key: event.key === ' ' ? 'Space' : event.key });
    }
  };

  const mobileKey = (event: KeyboardEvent<HTMLInputElement>) => {
    const special = new Set(['Enter', 'Backspace', 'Delete', 'Tab', 'Escape',
      'ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight']);
    if (special.has(event.key)) {
      event.preventDefault();
      enqueue({ kind: 'key', key: event.key });
    }
  };

  const touchBegin = (event: TouchEvent<HTMLDivElement>) => {
    if (!mobile || event.touches.length !== 1) return;
    touchStart.current = event.touches[0].clientY;
  };
  const touchEnd = (event: TouchEvent<HTMLDivElement>) => {
    if (!mobile || touchStart.current === null) return;
    const delta = touchStart.current - event.changedTouches[0].clientY;
    touchStart.current = null;
    if (Math.abs(delta) > 24) {
      suppressClickUntil.current = Date.now() + 400;
      enqueue({ kind: 'scroll', deltaY: Math.max(-1000, Math.min(1000, Math.round(delta * 2))) });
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

  return <div className={`akarnet-cloud-overlay ${mobile ? 'akarnet-cloud-mobile' : ''}`} role="presentation">
    <section className="akarnet-cloud-dialog" role="dialog" aria-modal="true"
      aria-labelledby="akarnet-cloud-title">
      <header className="akarnet-cloud-header">
        <div>
          <h2 id="akarnet-cloud-title">Anslut Åkarnet</h2>
          <p>Åkarnets inloggning visas från en separat webbläsare.</p>
        </div>
        <button type="button" className="akarnet-cloud-close" onClick={onClose}
          aria-label="Stäng Åkarnet-fönstret">Stäng</button>
      </header>
      <p role="status" className="akarnet-cloud-status">{status}</p>
      <div className="akarnet-cloud-browser" tabIndex={mobile ? -1 : 0} ref={browserRef}
        onClick={click} onKeyDown={desktopKey}
        onTouchStart={touchBegin} onTouchEnd={touchEnd}
        onPaste={mobile ? undefined : event => {
          const value = event.clipboardData.getData('text');
          if (!value || value.length > 256) return;
          event.preventDefault();
          enqueue({ kind: 'type', text: value });
        }}
        role="application" aria-label="Åkarnets webbläsare. Välj ett fält och skriv med tangentbordet.">
        {screen ? <img ref={imageRef} src={screen}
          alt="Åkarnets aktuella webbläsarfönster" draggable={false}/>
          : <p className="akarnet-cloud-loading">Öppnar Åkarnet …</p>}
      </div>
      {mobile ? <div className="akarnet-cloud-keyboard">
        <label htmlFor="akarnet-remote-keyboard">Mobilens tangentbord</label>
        <input id="akarnet-remote-keyboard" ref={keyboardRef}
          type="password" inputMode="text" autoComplete="off"
          autoCorrect="off" autoCapitalize="none" spellCheck={false}
          placeholder="Tryck här för att öppna tangentbordet"
          onInput={event => {
            // No text is kept in React state or in the local input. It is
            // relayed immediately to the selected Åkarnet field.
            const value = event.currentTarget.value;
            event.currentTarget.value = '';
            if (value) enqueue({ kind: 'type', text: value });
          }}
          onKeyDown={mobileKey}/>
        <div className="akarnet-cloud-keyboard-actions">
          <button type="button" onClick={() => enqueue({ kind: 'key', key: 'Backspace' })}>Radera</button>
          <button type="button" onClick={() => enqueue({ kind: 'key', key: 'Tab' })}>Nästa fält</button>
          <button type="button" onClick={() => {
            enqueue({ kind: 'key', key: 'Enter' });
            keyboardRef.current?.blur();
          }}>Enter</button>
          <button type="button" onClick={() => keyboardRef.current?.blur()}>Dölj tangentbord</button>
        </div>
        <p>Tryck på ett fält i Åkarnet-bilden och skriv. Dra över bilden för att rulla.</p>
      </div> : <p className="akarnet-cloud-hint">Klicka på ett fält i Åkarnet och skriv direkt med tangentbordet.</p>}
      {error && <p role="alert" className="akarnet-cloud-error">{error}</p>}
      <footer className="akarnet-cloud-footer">
        <button type="button" className="portal-minor-action" onClick={onClose}>Avbryt</button>
        <button type="button" className="portal-minor-action akarnet-cloud-confirm"
          disabled={busy} onClick={() => { void complete(); }}>
          {busy ? 'Verifierar …' : 'Jag har loggat in'}
        </button>
      </footer>
      <p className="akarnet-cloud-hint">Staging: browser-isoleringen är ännu inte godkänd för kunddrift.
        Använd inte riktiga kunders Åkarnet-konton.</p>
    </section>
  </div>;
}
