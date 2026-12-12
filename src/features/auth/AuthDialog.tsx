import { useEffect, useState } from 'react';
import type { ReactNode, FormEvent } from 'react';
import { loadAuthConfig, sendEmailCode, startGoogleLogin, verifyEmailCode } from '@/features/auth/authApi';
import type { AuthConfig, AuthUser } from '@/features/auth/authApi';

type Props = {
  brand: ReactNode;
  onClose: () => void;
  onSuccess: (user: AuthUser) => void;
  title?: string;
  notice?: string;
};

export function AuthDialog({ brand, onClose, onSuccess, title, notice }: Props) {
  const [email, setEmail] = useState('');
  const [code, setCode] = useState('');
  const [step, setStep] = useState<'email' | 'verify'>('email');
  const [config, setConfig] = useState<AuthConfig | null>(null);
  const [pending, setPending] = useState(false);
  const [error, setError] = useState('');
  const [delivery, setDelivery] = useState<{sent:boolean;message:string} | null>(null);
  const [retryUntil, setRetryUntil] = useState(0);
  const [now, setNow] = useState(Date.now);
  const remaining = Math.max(0, Math.ceil((retryUntil - now) / 1000));
  const retryLabel = remaining >= 60 ? Math.ceil(remaining / 60) + ' min' : remaining + ' s';
  useEffect(() => {
    if (!retryUntil) return;
    const timer = window.setInterval(() => setNow(Date.now()), 1000);
    return () => window.clearInterval(timer);
  }, [retryUntil]);

  useEffect(() => {
    let active = true;
    loadAuthConfig().then((result) => { if (active) setConfig(result); })
      .catch(() => { if (active) setError('Kan inte nå Taxoras server. Starta API:t och försök igen.'); });
    return () => { active = false; };
  }, []);

  const requestCode = async () => {
    if (pending || remaining > 0) return;
    setPending(true); setError('');
    try {
      const result = await sendEmailCode(email);
      const timestamp = Date.now();
      setNow(timestamp);
      setRetryUntil(timestamp + result.retryAfterSeconds * 1000);
      setDelivery(result);
      if (result.sent) setCode('');
      // Even if rate-limited, a previously issued code may still work.
      setStep('verify');
    } catch (cause) { setError(cause instanceof Error ? cause.message : 'Det gick inte att skicka koden.'); }
    finally { setPending(false); }
  };
  const start = (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    void requestCode();
  };

  const verify = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (pending || !/^\d{6}$/.test(code)) return;
    setPending(true); setError('');
    try { onSuccess(await verifyEmailCode(email, code)); }
    catch (cause) { setError(cause instanceof Error ? cause.message : 'Koden kunde inte verifieras.'); }
    finally { setPending(false); }
  };

  return (
    <div className="dialog-backdrop" onMouseDown={(event) => { if (event.target === event.currentTarget) onClose(); }}>
      <section role="dialog" aria-modal="true" aria-labelledby="auth-heading" className="dialog-card auth-card">
        <button type="button" className="dialog-close" aria-label="Stäng" onClick={onClose}>×</button>
        <div className="auth-brand">{brand}</div>
        {step === 'email' ? (
          <>
            <h2 id="auth-heading">{title ?? 'Logga in på Taxora'}</h2>
            <p>Logga in eller skapa ett konto på några sekunder. Du behöver inget lösenord.</p>
            <form onSubmit={start} className="auth-form">
              <label htmlFor="auth-email">E-postadress</label>
              <input id="auth-email" type="email" placeholder="namn@foretag.se" value={email}
                autoComplete="email" required maxLength={254} onChange={(event) => setEmail(event.target.value)} />
              <button className="button button-primary auth-submit" type="submit" disabled={pending || !config || remaining > 0}>
                {pending ? 'Skickar…' : remaining > 0 ? 'Försök igen om ' + retryLabel : 'Fortsätt med e-post'}
              </button>
            </form>
            <div className="auth-separator"><span>ELLER</span></div>
            <button type="button" className="auth-google" disabled={!config?.googleEnabled} onClick={startGoogleLogin}>
              <svg viewBox="0 0 48 48" width="22" height="22" aria-hidden="true">
                <path fill="#EA4335" d="M24 9.5c3.5 0 6.7 1.2 9.2 3.6l6.9-6.9C35.9 2.4 30.5 0 24 0 14.6 0 6.5 5.4 2.6 13.2l8 6.2C12.4 13.7 17.7 9.5 24 9.5Z"/>
                <path fill="#4285F4" d="M47 24.6c0-1.6-.1-3.1-.4-4.6H24v9h12.9c-.6 3-2.3 5.5-4.8 7.2l7.7 6C44.3 38 47 31.8 47 24.6Z"/>
                <path fill="#FBBC05" d="M10.5 28.6A14.5 14.5 0 0 1 9.8 24c0-1.6.3-3.1.7-4.6l-8-6.2A23.9 23.9 0 0 0 0 24c0 3.9.9 7.5 2.6 10.8l7.9-6.2Z"/>
                <path fill="#34A853" d="M24 48c6.5 0 11.9-2.1 15.9-5.8l-7.7-6c-2.2 1.4-4.9 2.3-8.2 2.3-6.3 0-11.6-4.2-13.5-9.9l-8 6.2C6.5 42.6 14.6 48 24 48Z"/>
              </svg>
              Fortsätt med Google
            </button>
            {config && !config.googleEnabled && <p className="auth-hint">Google-inloggning aktiveras när Google OAuth är konfigurerat.</p>}
          </>
        ) : (
          <>
            <h2 id="auth-heading">Kontrollera din e-post</h2>
            {delivery?.sent ? <p>En kod har skickats för leverans till <strong>{email}</strong>. Den gäller i 10 minuter.</p> : <p role="status">Ingen ny kod skickades till <strong>{email}</strong>. Använd en tidigare kod om den fortfarande gäller.</p>}
            {delivery && !delivery.sent && <p className="auth-hint">{delivery.message}</p>}
            <form onSubmit={verify} className="auth-form">
              <label htmlFor="auth-code">Sexsiffrig engångskod</label>
              <input id="auth-code" type="text" inputMode="numeric" autoComplete="one-time-code"
                placeholder="000000" pattern="[0-9]{6}" maxLength={6} value={code}
                onChange={(event) => setCode(event.target.value.replace(/\D/g, '').slice(0, 6))} required />
              <button className="button button-primary auth-submit" type="submit" disabled={pending || code.length !== 6}>
                {pending ? 'Verifierar…' : 'Verifiera och logga in'}
              </button>
            </form>
            <div className="auth-after">
              <button type="button" className="auth-text-button" onClick={() => { setStep('email'); setCode(''); setError(''); setRetryUntil(0); setDelivery(null); }}>Ändra e-postadress</button>
              <button type="button" className="auth-text-button" disabled={pending || remaining > 0} onClick={() => { void requestCode(); }}>{remaining > 0 ? 'Ny kod om ' + retryLabel : 'Skicka ny kod'}</button>
            </div>
          </>
        )}
        {notice && <p className="auth-error" role="alert">{notice}</p>}
        {error && <p className="auth-error" role="alert">{error}</p>}
        <p className="auth-legal">Genom att logga in bekräftar du att du har rätt att använda kontot. Företagsbehörighet och Åkarnet-åtkomst verifieras separat.</p>
      </section>
    </div>
  );
}
