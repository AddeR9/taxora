import { useEffect, useRef, useState } from 'react';
import type { KeyboardEvent, MouseEvent, TouchEvent } from 'react';
import { cloudLoginAction, cloudLoginClose, cloudLoginFinish, cloudLoginScreen } from '@/features/connections/connectionApi';
import '@/features/akarnet-login/akarnet-cloud-login.css';

type Props = {
  sessionId: string;
  device: 'desktop' | 'mobile';
  viewport: { width: number; height: number };
  onConnected: () => Promise<void>;
  onClose: () => void;
  onFailed: (message: string) => void;
};

export function AkarnetCloudLogin({ sessionId, device, viewport, onConnected, onClose, onFailed }: Props) {
  const mobile = device === 'mobile';
  const [screen, setScreen] = useState<string | null>(null);
  const [status, setStatus] = useState('Logga in på Åkarnet.');
  const [error, setError] = useState('');
  const browserRef = useRef<HTMLDivElement>(null);
  const imageRef = useRef<HTMLImageElement>(null);
  const keyboardRef = useRef<HTMLInputElement>(null);
  const touchStart = useRef<number | null>(null);
  const suppressClickUntil = useRef(0);
  const urlRef = useRef<string | null>(null);
  const queue = useRef<Promise<void>>(Promise.resolve());
  const pending = useRef(0);
  const finished = useRef(false);
  const callbacks = useRef({ onConnected, onClose, onFailed });
  callbacks.current = { onConnected, onClose, onFailed };

  useEffect(() => {
    let active = true;
    let timer: number | undefined;
    let failures = 0;
    let lastVerify = 0;
    let verifyFailures = 0;
    finished.current = false;
    const fail = (message: string) => {
      if (!active || finished.current) return;
      finished.current = true;
      keyboardRef.current?.blur();
      void cloudLoginClose(sessionId).catch(() => {});
      callbacks.current.onFailed(message);
      callbacks.current.onClose();
    };
    const tick = async () => {
      if (!active || finished.current) return;
      try {
        if (document.visibilityState !== 'visible' || pending.current > 0) return;
        // Never poll the start-grant endpoint. The worker checks the actual
        // authenticated Åkarnet page and persists the scoped session.
        if (Date.now() - lastVerify >= 2500) {
          lastVerify = Date.now();
          try {
            const result = await cloudLoginFinish(sessionId);
            if (!active || finished.current) return;
            verifyFailures = 0;
            if (result.status === 'connected') {
              finished.current = true;
              keyboardRef.current?.blur();
              setStatus('Åkarnet är anslutet.');
              callbacks.current.onClose();
              await callbacks.current.onConnected();
              return;
            }
            if (result.status === 'account_already_linked') {
              fail('Åkarnet-kontot är redan kopplat till ett annat företag. Logga in med ett annat Åkarnet-konto eller kontakta support.');
              return;
            }
            if (result.status === 'identity_mismatch') {
              fail('Åkarnet-kontot kunde inte verifieras för detta företag. Ingen ny anslutning sparades.');
              return;
            }
            if (result.status === 'session_ended') {
              fail('Inloggningssessionen avslutades innan den kunde verifieras. Anslut igen.');
              return;
            }
          } catch {
            if (!active || finished.current) return;
            if (++verifyFailures >= 3) {
              fail('Kunde inte verifiera Åkarnet-anslutningen. Anslut igen.');
              return;
            }
          }
        }
        if (!active || finished.current || pending.current > 0) return;
        const blob = await cloudLoginScreen(sessionId);
        if (!active || finished.current) return;
        const url = URL.createObjectURL(blob);
        if (urlRef.current) URL.revokeObjectURL(urlRef.current);
        urlRef.current = url;
        setScreen(url);
        failures = 0;
        if (!verifyFailures) setError('');
      } catch (failure) {
        if (!active || finished.current) return;
        const code = (failure as Error & { httpStatus?: number })?.httpStatus;
        if (code === 403 || code === 409) {
          fail(failure instanceof Error ? failure.message : 'Åkarnet-fönstret kunde inte visas.');
        } else if (++failures >= 3) {
          setError('Åkarnet-fönstret kunde inte visas. Stäng och försök igen.');
        }
      } finally {
        if (active && !finished.current && verifyFailures < 3)
          timer = window.setTimeout(() => { void tick(); }, failures >= 3 ? 1500 : 400);
      }
    };
    void tick();
    return () => {
      active = false;
      window.clearTimeout(timer);
      if (urlRef.current) URL.revokeObjectURL(urlRef.current);
      urlRef.current = null;
      // Explicit cancel closes the remote browser. On unmount/connection loss
      // the broker's existing idle/absolute expiry remains the safety net.
    };
  }, [sessionId]);

  const enqueue = (action: Parameters<typeof cloudLoginAction>[1]) => {
    if (finished.current) return;
    pending.current++;
    queue.current = queue.current.then(async () => {
      if (!finished.current) await cloudLoginAction(sessionId, action);
    }).catch(() => {
      if (!finished.current)
        setError('Åkarnet tog inte emot kommandot. Försök igen eller återanslut.');
    }).finally(() => { pending.current--; });
  };

  const cancel = () => {
    finished.current = true;
    keyboardRef.current?.blur();
    void cloudLoginClose(sessionId).catch(() => {});
    onClose();
  };

  const click = (event: MouseEvent<HTMLDivElement>) => {
    if (Date.now() < suppressClickUntil.current || finished.current) return;
    const bounds = imageRef.current?.getBoundingClientRect();
    if (!bounds || !bounds.width || !bounds.height ||
        event.clientX < bounds.left || event.clientX > bounds.right ||
        event.clientY < bounds.top || event.clientY > bounds.bottom) return;
    const x = Math.max(0, Math.min(viewport.width - 1,
      Math.floor((event.clientX - bounds.left) * viewport.width / bounds.width)));
    const y = Math.max(0, Math.min(viewport.height - 1,
      Math.floor((event.clientY - bounds.top) * viewport.height / bounds.height)));
    enqueue({ kind: 'click', x, y });
    if (mobile) keyboardRef.current?.focus({ preventScroll: true });
    else browserRef.current?.focus();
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
    if (event.nativeEvent.isComposing) return;
    const special = new Set(['Enter', 'Backspace', 'Delete', 'Tab', 'Escape',
      'ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight']);
    if (special.has(event.key)) {
      event.preventDefault();
      enqueue({ kind: 'key', key: event.key });
      if (event.key === 'Enter') keyboardRef.current?.blur();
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

  const relay = (field: HTMLInputElement) => {
    const marker = '\u200B';
    const value = field.value;
    field.value = marker;
    field.setSelectionRange(1, 1);
    if (!value) enqueue({ kind: 'key', key: 'Backspace' });
    else {
      const text = value.replace(marker, '');
      if (text) enqueue({ kind: 'type', text });
    }
  };

  return <div className={`akarnet-cloud-overlay ${mobile ? 'akarnet-cloud-mobile' : ''}`} role="presentation">
    <section className="akarnet-cloud-dialog" role="dialog" aria-modal="true"
      aria-labelledby="akarnet-cloud-title">
      <header className="akarnet-cloud-header">
        <div>
          <h2 id="akarnet-cloud-title">Anslut Åkarnet</h2>
          <p role="status">{status}</p>
        </div>
        <button type="button" className="akarnet-cloud-close" onClick={cancel}>Avbryt</button>
      </header>
      <div className="akarnet-cloud-browser" tabIndex={mobile ? -1 : 0} ref={browserRef}
        onClick={click} onKeyDown={desktopKey}
        onTouchStart={touchBegin} onTouchEnd={touchEnd} onTouchCancel={() => { touchStart.current = null; }}
        onWheel={mobile ? undefined : event => {
          if (event.deltaY) enqueue({ kind: 'scroll', deltaY: Math.max(-1000, Math.min(1000, Math.round(event.deltaY))) });
        }}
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
      {mobile && <input ref={keyboardRef} className="akarnet-keyboard-proxy"
          aria-label="Inmatning till valt fält i Åkarnet"
          type="password" inputMode="text" autoComplete="off" tabIndex={-1}
          autoCorrect="off" autoCapitalize="none" spellCheck={false}
          onFocus={event => {
            event.currentTarget.value = '\u200B';
            event.currentTarget.setSelectionRange(1, 1);
          }}
          onBlur={event => { event.currentTarget.value = ''; }}
          onInput={event => {
            if (!(event.nativeEvent as InputEvent).isComposing) relay(event.currentTarget);
          }}
          onCompositionEnd={event => relay(event.currentTarget)}
          onKeyDown={mobileKey}/>}
      {error && <p role="alert" className="akarnet-cloud-error">{error}</p>}
      <p className="akarnet-cloud-hint">Fönstret stängs automatiskt när kontot har verifierats. Staging – använd inte riktiga kundkonton.</p>
    </section>
  </div>;
}
