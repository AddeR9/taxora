import { useEffect, useState } from 'react';
import type { FormEvent } from 'react';
import { getAccountProfile, saveAccountProfile } from './accountHubApi';

export function AccountProfileCard({ email }: { email: string }) {
  const [companyName, setCompanyName] = useState('');
  const [firstName, setFirstName] = useState('');
  const [lastName, setLastName] = useState('');
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [notice, setNotice] = useState('');
  const [error, setError] = useState('');

  useEffect(() => {
    let active = true;
    getAccountProfile().then(profile => {
      if (!active) return;
      setCompanyName(profile.companyName ?? '');
      setFirstName(profile.firstName ?? '');
      setLastName(profile.lastName ?? '');
    }).catch(err => {
      if (active) setError(err instanceof Error ? err.message : 'Kunde inte hämta kontouppgifter.');
    }).finally(() => { if (active) setLoading(false); });
    return () => { active = false; };
  }, []);

  const save = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (saving) return;
    setSaving(true); setNotice(''); setError('');
    try {
      const profile = await saveAccountProfile(companyName.trim(), firstName.trim(), lastName.trim());
      setCompanyName(profile.companyName ?? '');
      setFirstName(profile.firstName ?? '');
      setLastName(profile.lastName ?? '');
      setNotice('Dina uppgifter har sparats.');
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Kunde inte spara uppgifterna.');
    } finally { setSaving(false); }
  };

  return <section className="portal-panel taxora-profile-card" aria-labelledby="taxora-account-heading">
    <span className="portal-step">01 · KONTO</span>
    <h2 id="taxora-account-heading">Ditt Taxora-konto</h2>
    {loading ? <p className="portal-muted">Hämtar din profil …</p> :
      <form onSubmit={event => { void save(event); }} className="taxora-profile-form">
        <div className="taxora-profile-fields">
          <label className="taxora-company-field">
            <span>Bolagsnamn</span>
            <input type="text" autoComplete="organization" maxLength={160} required
              value={companyName} onChange={event => setCompanyName(event.target.value)} disabled={saving}/>
          </label>
          <label>
            <span>Förnamn</span>
            <input type="text" autoComplete="given-name" maxLength={80} required value={firstName}
              onChange={event => setFirstName(event.target.value)} disabled={saving}/>
          </label>
          <label>
            <span>Efternamn</span>
            <input type="text" autoComplete="family-name" maxLength={80} required value={lastName}
              onChange={event => setLastName(event.target.value)} disabled={saving}/>
          </label>
        </div>
        <p className="taxora-profile-email">E-post: <strong>{email}</strong></p>
        <button type="submit" className="portal-minor-action" disabled={saving}>
          {saving ? 'Sparar …' : 'Spara uppgifter'}
        </button>
      </form>}
    {notice && <p className="taxora-inline-success" role="status">{notice}</p>}
    {error && <p className="taxora-inline-error" role="alert">{error}</p>}
  </section>;
}
