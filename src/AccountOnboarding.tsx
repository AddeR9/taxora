import { useEffect, useState } from 'react';
import type { ReactNode } from 'react';
import { getAccountProfile } from './accountHubApi';
import type { AccountProfile, ProfilePortal } from './accountHubApi';
import { ProfileForm, useProfileLanguage } from './AccountProfileCard';
import { logout } from './authApi';
import './dashboard.css';
import './onboarding.css';

export function AccountOnboarding({ brand, portal, onLogout, children }: {
  brand: ReactNode; portal: ProfilePortal; onLogout: () => void; children: (profile: AccountProfile) => ReactNode;
}) {
  const [profile, setProfile] = useState<AccountProfile | null>(null);
  const [failed, setFailed] = useState(false);
  const [attempt, setAttempt] = useState(0);
  const [signingOut, setSigningOut] = useState(false);
  const [logoutError, setLogoutError] = useState(false);
  const { language, t, toggle } = useProfileLanguage();
  useEffect(() => {
    let active = true;
    setFailed(false);
    getAccountProfile(portal).then(value => { if (active) setProfile(value); })
      .catch(() => { if (active) setFailed(true); });
    return () => { active = false; };
  }, [portal, attempt]);

  if (profile?.complete) return <>{children(profile)}</>;
  const signOut = async () => {
    setSigningOut(true); setLogoutError(false);
    try { await logout(); onLogout(); }
    catch { setLogoutError(true); setSigningOut(false); }
  };
  return <div className="portal-shell taxora-onboarding">
    <header className="portal-header"><div className="portal-header-inner">
      <div className="taxora-onboarding-brand">{brand}</div>
      <div className="portal-header-actions">
        <button type="button" className="portal-signout" onClick={toggle} aria-label={language === 'sv' ? 'English' : 'Svenska'}>{language === 'sv' ? 'EN' : 'SV'}</button>
        <button type="button" className="portal-signout" disabled={signingOut} onClick={() => void signOut()}>{t.logout}</button>
      </div>
    </div></header>
    <main className="taxora-onboarding-main">
      <section className="portal-panel taxora-onboarding-panel" aria-labelledby="onboarding-heading">
        <h1 id="onboarding-heading">{t.heading}</h1><p className="portal-intro">{t.intro}</p>
        {logoutError && <p role="alert" className="taxora-inline-error">{t.error}</p>}
        {failed ? <><p role="alert">{t.failed}</p><button className="portal-minor-action" onClick={() => setAttempt(n => n + 1)}>{t.retry}</button></> :
          profile ? <ProfileForm profile={profile} portal={portal} onboarding language={language} onSaved={setProfile}/> :
          <p role="status" className="portal-muted">{t.loading}</p>}
      </section>
    </main>
  </div>;
}
