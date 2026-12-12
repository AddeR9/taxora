import { useEffect, useState } from 'react';
import type { FormEvent } from 'react';
import { getAccountProfile, saveAccountProfile } from '@/features/onboarding/accountHubApi';
import type { AccountProfile, ProfilePortal } from '@/features/onboarding/accountHubApi';
import '@/features/onboarding/onboarding.css';

const words = {
  sv: { heading: 'Komplettera dina kontouppgifter', intro: 'Fyll i uppgifterna nedan innan du kan använda Taxora.', company: 'Företagsnamn', first: 'Förnamn', last: 'Efternamn', phone: 'Telefonnummer', org: 'Organisationsnummer (frivilligt)', email: 'Verifierad e-postadress', required: 'Alla fält utom organisationsnummer är obligatoriska.', save: 'Spara uppgifter', next: 'Spara och fortsätt', saving: 'Sparar …', saved: 'Dina uppgifter har sparats.', loading: 'Hämtar kontouppgifter …', failed: 'Kunde inte hämta kontouppgifter.', retry: 'Försök igen', error: 'Kontrollera dina uppgifter och försök igen.', logout: 'Logga ut', account: 'Ditt Taxora-konto' },
  en: { heading: 'Complete your account details', intro: 'Enter your details before you can use Taxora.', company: 'Company name', first: 'First name', last: 'Last name', phone: 'Phone number', org: 'Organisation number (optional)', email: 'Verified email address', required: 'All fields except the organisation number are required.', save: 'Save details', next: 'Save and continue', saving: 'Saving …', saved: 'Your details have been saved.', loading: 'Loading account details …', failed: 'Could not load account details.', retry: 'Try again', error: 'Check your details and try again.', logout: 'Sign out', account: 'Your Taxora account' }
};
type Language = keyof typeof words;
export function useProfileLanguage() {
  const [language, setLanguage] = useState<Language>(() => localStorage.getItem('taxora-profile-language') === 'en' ? 'en' : 'sv');
  return { language, t: words[language], toggle: () => setLanguage(previous => {
    const next = previous === 'sv' ? 'en' : 'sv';
    localStorage.setItem('taxora-profile-language', next);
    return next;
  }) };
}

function validOrg(value: string) {
  if (!value.trim()) return true;
  const digits = value.trim().replaceAll('-', '');
  if (!/^\d{10}$/.test(digits)) return false;
  return [...digits].reduce((sum, digit, i) => {
    const n = Number(digit) * (i % 2 === 0 ? 2 : 1);
    return sum + Math.floor(n / 10) + n % 10;
  }, 0) % 10 === 0;
}

export function ProfileForm({ profile, portal, onboarding = false, language, onSaved }: {
  profile: AccountProfile; portal: ProfilePortal; onboarding?: boolean; language: Language;
  onSaved?: (profile: AccountProfile) => void;
}) {
  const t = words[language];
  const [companyName, setCompanyName] = useState(profile.companyName ?? '');
  const [firstName, setFirstName] = useState(profile.firstName ?? '');
  const [lastName, setLastName] = useState(profile.lastName ?? '');
  const [phoneNumber, setPhoneNumber] = useState(profile.phoneNumber ?? '');
  const [organizationNumber, setOrganizationNumber] = useState(profile.organizationNumber ?? '');
  const [saving, setSaving] = useState(false);
  const [notice, setNotice] = useState('');
  const [error, setError] = useState('');
  const validText = (value: string) => Boolean(value.trim()) && !/[\x00-\x1f\x7f]/.test(value);
  const validPhone = /^\+?[0-9]{7,15}$/.test(phoneNumber.replace(/[ ()-]/g, ''));
  const validNumber = !profile.canEditCompany || validOrg(organizationNumber);
  const valid = [companyName, firstName, lastName].every(validText) && validPhone && validNumber;

  const save = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (!valid || saving) return;
    setSaving(true); setNotice(''); setError('');
    try {
      const saved = await saveAccountProfile({ companyName: companyName.trim(), firstName: firstName.trim(),
        lastName: lastName.trim(), phoneNumber: phoneNumber.trim(), organizationNumber: organizationNumber.trim() }, portal);
      setCompanyName(saved.companyName); setFirstName(saved.firstName ?? ''); setLastName(saved.lastName ?? '');
      setPhoneNumber(saved.phoneNumber ?? ''); setOrganizationNumber(saved.organizationNumber ?? '');
      setNotice(t.saved); onSaved?.(saved);
    } catch (err) { setError(language === 'sv' && err instanceof Error ? err.message : t.error); }
    finally { setSaving(false); }
  };

  return <form onSubmit={event => void save(event)} className="taxora-profile-form taxora-onboarding-form">
    <p className="portal-muted">{t.required}</p>
    <div className="taxora-profile-fields">
      <label><span>{t.first} *</span><input autoComplete="given-name" maxLength={80} required value={firstName} onChange={e => setFirstName(e.target.value)} disabled={saving}/></label>
      <label><span>{t.last} *</span><input autoComplete="family-name" maxLength={80} required value={lastName} onChange={e => setLastName(e.target.value)} disabled={saving}/></label>
      <label className="taxora-company-field"><span>{t.company} *</span><input autoComplete="organization" maxLength={160} required value={companyName} onChange={e => setCompanyName(e.target.value)} readOnly={!profile.canEditCompany} disabled={saving}/></label>
      <label className="taxora-company-field"><span>{t.phone} *</span><input type="tel" autoComplete="tel" maxLength={32} required placeholder="070 123 45 67" value={phoneNumber} onChange={e => setPhoneNumber(e.target.value)} disabled={saving}/></label>
      <label className="taxora-company-field"><span>{t.org}</span><input inputMode="numeric" maxLength={24} placeholder="XXXXXX-XXXX" value={organizationNumber} onChange={e => setOrganizationNumber(e.target.value)} readOnly={!profile.canEditCompany} disabled={saving}/></label>
      <label className="taxora-company-field"><span>{t.email}</span><input type="email" value={profile.email} readOnly/></label>
    </div>
    {phoneNumber.trim() && !validPhone && <p className="taxora-inline-error" role="status">{language === 'sv' ? 'Ange ett giltigt telefonnummer (7–15 siffror).' : 'Enter a valid phone number (7–15 digits).'}</p>}
    {!validNumber && <p className="taxora-inline-error" role="status">{language === 'sv' ? 'Kontrollera organisationsnumret eller lämna fältet tomt.' : 'Check the organisation number or leave it blank.'}</p>}
    <button type="submit" className={onboarding ? 'button button-primary taxora-onboarding-submit' : 'portal-minor-action'} disabled={saving || !valid}>{saving ? t.saving : onboarding ? t.next : t.save}</button>
    {notice && !onboarding && <p className="taxora-inline-success" role="status">{notice}</p>}
    {error && <p className="taxora-inline-error" role="alert">{error}</p>}
  </form>;
}

export function AccountProfileCard({ portal = 'taxi' }: { email: string; portal?: ProfilePortal }) {
  const [profile, setProfile] = useState<AccountProfile | null>(null);
  const [failed, setFailed] = useState(false);
  const [attempt, setAttempt] = useState(0);
  const { language, t, toggle } = useProfileLanguage();
  useEffect(() => {
    let active = true;
    setFailed(false);
    getAccountProfile(portal).then(value => { if (active) setProfile(value); })
      .catch(() => { if (active) setFailed(true); });
    return () => { active = false; };
  }, [portal, attempt]);
  return <section className="portal-panel taxora-profile-card" aria-label={t.account}>
    <div className="taxora-onboarding-heading"><h2>{t.account}</h2><button className="portal-minor-action" type="button" onClick={toggle}>{language === 'sv' ? 'EN' : 'SV'}</button></div>
    {failed ? <><p role="alert">{t.failed}</p><button className="portal-minor-action" onClick={() => setAttempt(n => n + 1)}>{t.retry}</button></> :
      profile ? <ProfileForm profile={profile} portal={portal} language={language}/> : <p className="portal-muted">{t.loading}</p>}
  </section>;
}
