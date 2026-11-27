import { useEffect, useState } from 'react';
import type { ReactNode } from 'react';
import { AdminPortal } from './AdminPortal';
import { logout } from './authApi';
import './admin-portal.css';

type Role = 'support' | 'superadmin';
type Session = { eligible: boolean; role: Role | null; freshEmail: boolean };
export function AdminAccess({ brand, onLogout, userId }: { brand: ReactNode; onLogout: () => void; userId: string }) {
  const [session, setSession] = useState<Session | null>(null);
  const [code, setCode] = useState('');
  const [error, setError] = useState('');
  const [busy, setBusy] = useState(false);
  useEffect(() => {
    const controller = new AbortController();
    fetch('/api/admin/session', {credentials:'include', cache:'no-store', signal:controller.signal})
      .then(async r => { if (!r.ok) throw new Error('Admininloggningen är inte aktiverad.'); const s = await r.json() as Session; if (!controller.signal.aborted) setSession(s); })
      .catch(e => { if (!controller.signal.aborted) setError(e instanceof Error ? e.message : 'Kunde inte öppna admininloggning.'); });
    return () => controller.abort();
  }, []);
  const signOut = async () => { setBusy(true); try { await logout(); onLogout(); } catch { setError('Utloggningen misslyckades.'); } finally { setBusy(false); } };
  const verify = async () => {
    if (!session || busy || !/^\d{6}$/.test(code)) return;
    setBusy(true); setError('');
    try {
      const csrf = await fetch('/api/auth/csrf', {credentials:'include',cache:'no-store'});
      if (!csrf.ok) throw new Error('Uppdatera sidan och försök igen.');
      const { token } = await csrf.json();
      const r = await fetch('/api/admin/session', {method:'POST',credentials:'include',cache:'no-store',headers:{'Content-Type':'application/json','X-Taxora-CSRF':token},body:JSON.stringify({code})});
      if (!r.ok) throw new Error(r.status === 429 ? 'För många försök. Försök igen senare.' : r.status === 403 ? 'Logga in på nytt med e-postkod.' : 'Ogiltig eller redan använd kod.');
      const {role} = await r.json() as {role:Role};
      setSession({...session, role});
    } catch(e) { setError(e instanceof Error ? e.message : 'Verifieringen misslyckades.'); }
    finally { setCode(''); setBusy(false); }
  };
  if (session?.role) return <AdminPortal brand={brand} onLogout={onLogout} role={session.role}/>;
  return <div className="portal-shell"><main className="portal-main"><div className="taxora-admin-panel" style={{maxWidth:500,margin:'32px auto'}}>
    {brand}<h1>Taxora Admin & Support</h1>
    <p>Intern arbetsyta. Separat säkerhetskontroll.</p>
    {error && <p role="alert" className="taxora-admin-error">{error}</p>}
    {!session && !error && <p role="status">Kontrollerar behörighet…</p>}
    {session && !session.eligible && <p>Kontot har inte tilldelats en intern roll.</p>}
    {(!session || !session.eligible) && <p>Kontots ID för behörighetstilldelning: <code style={{overflowWrap:'anywhere'}}>{userId}</code></p>}
    {session?.eligible && !session.freshEmail && <p>Logga ut och logga in igen med e-postkod för att verifiera din identitet.</p>}
    {session?.eligible && session.freshEmail && <form className="taxora-admin-search" onSubmit={e=>{e.preventDefault();void verify();}}><label>Kod från autentiseringsappen<input inputMode="numeric" autoComplete="one-time-code" maxLength={6} value={code} onChange={e=>setCode(e.target.value.replace(/\D/g,''))}/></label><button type="submit" disabled={busy||code.length!==6}>Verifiera</button></form>}
    <p><button type="button" disabled={busy} onClick={signOut}>Logga ut</button></p>
  </div></main></div>;
}
