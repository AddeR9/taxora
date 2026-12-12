import { useEffect, useState } from 'react';
import type { ReactNode } from 'react';
import { getAccountProfile } from '@/features/onboarding/accountHubApi';
import type { AccountProfile, ProfilePortal } from '@/features/onboarding/accountHubApi';
import { ProfileForm, useProfileLanguage } from '@/features/onboarding/AccountProfileCard';
import { logout } from '@/features/auth/authApi';
import { PushSettings, usePushSettings } from '@/features/push/PushSettings';
import { disconnectPush } from '@/features/push/pushApi';
import '@/shared/ui/dashboard.css';
import '@/features/onboarding/onboarding.css';

export function AccountOnboarding({ brand, portal, userId, onLogout, children }: {
  brand: ReactNode; portal: ProfilePortal; userId: string; onLogout: () => void; children: (profile: AccountProfile) => ReactNode;
}) {
  const [profile, setProfile] = useState<AccountProfile | null>(null);
  const [offerPush, setOfferPush] = useState(false);
  const [pushBusy, setPushBusy] = useState(false);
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

  if (profile?.complete && !offerPush) return <>{children(profile)}</>;
  const signOut = async () => {
    setSigningOut(true); setLogoutError(false);
    try { if (offerPush) await disconnectPush(); await logout(); onLogout(); }
    catch { setLogoutError(true); setSigningOut(false); }
  };
  return <div className="portal-shell taxora-onboarding">
    <header className="portal-header"><div className="portal-header-inner">
      <div className="taxora-onboarding-brand">{brand}</div>
      <div className="portal-header-actions">
        <button type="button" className="portal-signout" onClick={toggle} aria-label={language === 'sv' ? 'English' : 'Svenska'}>{language === 'sv' ? 'EN' : 'SV'}</button>
        <button type="button" className="portal-signout" disabled={signingOut || pushBusy} onClick={() => void signOut()}>{t.logout}</button>
      </div>
    </div></header>
    <main className="taxora-onboarding-main">
      <section className="portal-panel taxora-onboarding-panel" aria-labelledby="onboarding-heading">
        {!offerPush && <><h1 id="onboarding-heading">{t.heading}</h1><p className="portal-intro">{t.intro}</p></>}
        {logoutError && <p role="alert" className="taxora-inline-error">{t.error}</p>}
        {offerPush ? <NotificationOnboarding userId={userId} language={language} onBusyChange={setPushBusy} onContinue={() => setOfferPush(false)}/> : failed ? <><p role="alert">{t.failed}</p><button className="portal-minor-action" onClick={() => setAttempt(n => n + 1)}>{t.retry}</button></> :
          profile ? <ProfileForm profile={profile} portal={portal} onboarding language={language} onSaved={saved => { setProfile(saved); if (saved.complete && portal === 'taxi') { setPushBusy(true); setOfferPush(true); } }}/> :
          <p role="status" className="portal-muted">{t.loading}</p>}
      </section>
    </main>
  </div>;
}

function NotificationOnboarding({ userId, language, onContinue, onBusyChange }: { userId: string; language: 'sv' | 'en'; onContinue: () => void; onBusyChange: (busy: boolean) => void }) {
  const state = usePushSettings(userId);
  useEffect(() => { onBusyChange(state.busy); }, [state.busy, onBusyChange]);
  const sv = language === 'sv';
  return <>
    <div className="taxora-push-intro">
      <span className="taxora-push-illustration" aria-hidden="true"><svg width="30" height="30" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.6" strokeLinecap="round" strokeLinejoin="round"><path d="M18 8a6 6 0 0 0-12 0c0 7-3 7-3 9h18c0-2-3-2-3-9M10 21h4"/></svg></span>
      <h1 id="onboarding-heading">{sv ? 'Missa inga viktiga påminnelser' : 'Never miss an important reminder'}</h1>
      <p className="portal-intro">{sv ? 'Få påminnelser från din redovisningsbyrå när månadsrapporter saknas.' : 'Receive reminders from your accounting firm when monthly reports are missing.'}</p>
    </div>
    {state.active ? <button className="button button-primary taxora-onboarding-submit" onClick={onContinue}>{sv ? 'Fortsätt till Taxora' : 'Continue to Taxora'}</button> :
      <><PushSettings state={state} language={language} onboarding onEnabled={onContinue}/>
      <button type="button" className="taxora-push-skip" disabled={state.busy} onClick={onContinue}>{sv ? 'Inte just nu' : 'Not now'}</button></>}
  </>;
}
