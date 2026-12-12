import { useEffect, useState } from 'react';
import type { ReactNode } from 'react';
import { AdminPortal } from '@/features/admin/AdminPortal';
import { logout } from '@/features/auth/authApi';
import '@/features/admin/admin-portal.css';

type Role = 'support' | 'superadmin';
type Session = { eligible: boolean; role: Role | null; freshEmail: boolean; enrollmentAvailable: boolean; enrollmentStatus: string };
export function AdminAccess({ brand, onLogout, userId }: { brand: ReactNode; onLogout: () => void; userId: string }) {
  const [session, setSession] = useState<Session | null>(null);
  const [invite, setInvite] = useState('');
  const [enrollment, setEnrollment] = useState<{secret:string;ticket:string} | null>(null);
  const [copied, setCopied] = useState(false);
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
  const startEnrollment = async () => {
    if (busy || invite.length < 32) return;
    setBusy(true);setError('');
    try {
      const csrf = await fetch('/api/auth/csrf',{credentials:'include',cache:'no-store'});
      if (!csrf.ok) throw new Error('Uppdatera sidan.');
      const {token} = await csrf.json();
      const r = await fetch('/api/admin/session/enroll/start',{method:'POST',credentials:'include',cache:'no-store',headers:{'Content-Type':'application/json','X-Taxora-CSRF':token},body:JSON.stringify({token:invite})});
      if (!r.ok) throw new Error(r.status===429?'För många försök. Försök igen senare.':'Aktiveringskoden är ogiltig eller har gått ut. Logga in på nytt vid behov.');
      setEnrollment(await r.json());setInvite('');setCopied(false);
    } catch(e) {setError(e instanceof Error?e.message:'Aktiveringen misslyckades.');}
    finally {setBusy(false);}
  };
  const verify = async () => {
    if (!session || busy || !/^\d{6}$/.test(code)) return;
    setBusy(true); setError('');
    try {
      const csrf = await fetch('/api/auth/csrf', {credentials:'include',cache:'no-store'});
      if (!csrf.ok) throw new Error('Uppdatera sidan och försök igen.');
      const { token } = await csrf.json();
      const r = await fetch(enrollment ? '/api/admin/session/enroll/confirm' : '/api/admin/session', {method:'POST',credentials:'include',cache:'no-store',headers:{'Content-Type':'application/json','X-Taxora-CSRF':token},body:JSON.stringify(enrollment ? {code,ticket:enrollment.ticket} : {code})});
      if (!r.ok) throw new Error(r.status === 429 ? 'För många försök. Försök igen senare.' : r.status === 403 ? 'Logga in på nytt med e-postkod.' : 'Ogiltig eller redan använd kod.');
      const {role} = await r.json() as {role:Role};
      setEnrollment(null);setSession({...session, role, eligible:true, enrollmentAvailable:false,enrollmentStatus:'enrolled'});
    } catch(e) { setError(e instanceof Error ? e.message : 'Verifieringen misslyckades.'); }
    finally { setCode(''); setBusy(false); }
  };
  if (session?.role) return <AdminPortal brand={brand} onLogout={onLogout} role={session.role}/>;
  return <div className="portal-shell"><main className="portal-main"><div className="taxora-admin-panel" style={{maxWidth:500,margin:'32px auto'}}>
    {brand}<h1>Taxora Admin & Support</h1>
    <p>Intern arbetsyta. Separat säkerhetskontroll.</p>
    {error && <p role="alert" className="taxora-admin-error">{error}</p>}
    {!session && !error && <p role="status">Kontrollerar behörighet…</p>}
    {session && !session.eligible && !session.enrollmentAvailable && <p role="status">{({
      not_assigned:'Kontot har inte tilldelats en intern roll.',
      invitation_missing:'Intern roll tilldelad. MFA-inbjudan saknas.',
      invalid_token_length:'Intern roll tilldelad. Aktiveringskoden måste vara 32–128 tecken.',
      invalid_expiry:'Intern roll tilldelad. Inbjudans utgångstid är felaktig.',
      expired:'Intern roll tilldelad. MFA-inbjudan har gått ut.',
      expiry_too_far:'Intern roll tilldelad. Inbjudan får gälla högst 24 timmar.',
      invalid_configured_key:'Intern roll tilldelad. MFA-konfigurationen behöver kontrolleras.'
    } as Record<string,string>)[session.enrollmentStatus] ?? 'Aktiveringen behöver kontrolleras.'}</p>}
    {(!session || (!session.eligible && !session.enrollmentAvailable)) && <p>Kontots ID för behörighetstilldelning: <code style={{overflowWrap:'anywhere'}}>{userId}</code></p>}
    {(session?.eligible || session?.enrollmentAvailable) && !session.freshEmail && <p>Logga ut och logga in igen med e-postkod för att verifiera din identitet.</p>}
    {session?.enrollmentAvailable && session.freshEmail && !enrollment && <form className="taxora-admin-search" onSubmit={e=>{e.preventDefault();void startEnrollment();}}>
      <h2>Aktivera tvåstegsverifiering</h2><p>Ange din engångsinbjudan från Taxoras administratör.</p>
      <label>Aktiveringskod<input type="password" autoComplete="off" maxLength={128} value={invite} onChange={e=>setInvite(e.target.value)}/></label>
      <button type="submit" disabled={busy||invite.length<32}>Fortsätt</button>
    </form>}
    {enrollment && <section><h2>Anslut autentiseringsapp</h2><p>Lägg till ett tidsbaserat konto i din app med namnet Taxora. Kopiera nyckeln och ange den manuellt. Bekräfta sedan med appens sexsiffriga kod.</p>
      <label>Konfigurationsnyckel<input readOnly value={enrollment.secret} style={{width:'100%',fontFamily:'monospace'}} onFocus={e=>e.target.select()}/></label>
      <p><button type="button" onClick={async()=>{try{await navigator.clipboard.writeText(enrollment.secret);setCopied(true);}catch{setError('Markera och kopiera nyckeln manuellt.');}}}>{copied?'Kopierad':'Kopiera nyckel'}</button></p>
      <p>Nyckeln visas bara under denna aktivering. Slutför inom fem minuter. Dela den inte med någon.</p><button type="button" onClick={()=>{setEnrollment(null);setCode('');setCopied(false);setError('');}}>Börja om</button></section>}
    {(session?.eligible || !!enrollment) && session?.freshEmail && <form className="taxora-admin-search" onSubmit={e=>{e.preventDefault();void verify();}}><label>Kod från autentiseringsappen<input inputMode="numeric" autoComplete="one-time-code" maxLength={6} value={code} onChange={e=>setCode(e.target.value.replace(/\D/g,''))}/></label><button type="submit" disabled={busy||code.length!==6}>Verifiera</button></form>}
    <p><button type="button" disabled={busy} onClick={signOut}>Logga ut</button></p>
  </div></main></div>;
}
