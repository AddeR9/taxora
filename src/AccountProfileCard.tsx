import { useEffect, useState } from 'react';
import { getAccountProfile, saveAccountProfile } from './accountHubApi';
import { usePortalLanguage } from './portalI18n';

export function AccountProfileCard({ email }: { email: string }) {
  const { language, t } = usePortalLanguage();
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
      setFirstName(profile.firstName ?? '');
      setLastName(profile.lastName ?? '');
    }).catch(err => {
      if (active) setError(language === 'en' ? t('profile.loadError') : err instanceof Error ? err.message : t('profile.loadError'));
    }).finally(() => { if (active) setLoading(false); });
    return () => { active = false; };
  }, []);

  const save = async (event: React.FormEvent) => {
    event.preventDefault();
    if (saving) return;
    setSaving(true); setNotice(''); setError('');
    try {
      const profile = await saveAccountProfile(firstName.trim(), lastName.trim());
      setFirstName(profile.firstName ?? '');
      setLastName(profile.lastName ?? '');
      setNotice('profile.saved');
    } catch (err) {
      setError(language === 'en' ? t('profile.saveError') : err instanceof Error ? err.message : t('profile.saveError'));
    } finally { setSaving(false); }
  };

  return <section className="portal-panel taxora-profile-card" aria-labelledby="taxora-account-heading">
    <span className="portal-step">{t('profile.step')}</span>
    <h2 id="taxora-account-heading">{t('profile.title')}</h2>
    {loading ? <p className="portal-muted">{t('profile.loading')}</p> :
      <form onSubmit={event => { void save(event); }} className="taxora-profile-form">
        <div className="taxora-profile-fields">
          <label>
            <span>{t('profile.first')}</span>
            <input type="text" autoComplete="given-name" maxLength={80} required value={firstName}
              onChange={event => setFirstName(event.target.value)} disabled={saving}/>
          </label>
          <label>
            <span>{t('profile.last')}</span>
            <input type="text" autoComplete="family-name" maxLength={80} required value={lastName}
              onChange={event => setLastName(event.target.value)} disabled={saving}/>
          </label>
        </div>
        <p className="taxora-profile-email">{t('profile.email')} <strong>{email}</strong></p>
        <button type="submit" className="portal-minor-action" disabled={saving}>
          {saving ? t('profile.saving') : t('profile.save')}
        </button>
      </form>}
    {notice && <p className="taxora-inline-success" role="status">{t(notice)}</p>}
    {error && <p className="taxora-inline-error" role="alert">{error}</p>}
  </section>;
}
