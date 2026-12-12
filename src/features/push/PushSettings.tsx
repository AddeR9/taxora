import { useEffect, useState } from 'react';
import { pushApi, pushRegistration, supportedPush } from '@/features/push/pushApi';
import { InstallAppButton } from '@/features/push/InstallAppButton';

type Language = 'sv' | 'en';
const copy = {
  sv: { title: 'Notiser', intro: 'Få påminnelser från din redovisningsbyrå även när Taxora är stängd.', activate: 'Aktivera notiser', disable: 'Stäng av notiser', active: 'Notiser är aktiverade på den här enheten.', inactive: 'Notiser är avstängda på den här enheten.', blocked: 'Notiser är blockerade. Tillåt notiser i webbläsarens webbplatsinställningar och försök igen.', unsupported: 'Notiser kräver en webbläsare med stöd för Web Push. På iPhone och iPad: lägg till Taxora på hemskärmen och öppna appen därifrån.', unavailable: 'Notiser är ännu inte tillgängliga.', loading: 'Kontrollerar notisstöd …', error: 'Notiser kunde inte uppdateras. Försök igen.', loadError: 'Notisinställningarna kunde inte hämtas.', denied: 'Notiser tilläts inte. Du kan aktivera dem senare.', retry: 'Försök igen' },
  en: { title: 'Notifications', intro: 'Receive reminders from your accounting firm even when Taxora is closed.', activate: 'Enable notifications', disable: 'Turn off notifications', active: 'Notifications are enabled on this device.', inactive: 'Notifications are turned off on this device.', blocked: 'Notifications are blocked. Allow notifications in your browser site settings and try again.', unsupported: 'Notifications require a browser that supports Web Push. On iPhone and iPad, add Taxora to your Home Screen and open it from there.', unavailable: 'Notifications are not available yet.', loading: 'Checking notification support …', error: 'Could not update notifications. Try again.', loadError: 'Could not load notification settings.', denied: 'Notifications were not allowed. You can enable them later.', retry: 'Try again' }
};
function decodeKey(key: string) {
  return Uint8Array.from(atob(key.replace(/-/g, '+').replace(/_/g, '/').padEnd(Math.ceil(key.length / 4) * 4, '=')), c => c.charCodeAt(0));
}
function preference(key: string, value?: boolean) {
  try {
    if (value !== undefined) { if (value) localStorage.setItem(key, '1'); else localStorage.removeItem(key); }
    return localStorage.getItem(key) === '1';
  } catch { return false; }
}
async function subscribe(publicKey: string) {
  const registration = await pushRegistration();
  let sub = await registration.pushManager.getSubscription();
  if (sub) {
    const status = await pushApi.status(sub.endpoint);
    if (status.subscribed) return;
    // Never associate a previous account's browser endpoint with this account.
    await sub.unsubscribe(); sub = null;
  }
  sub = await registration.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: decodeKey(publicKey) });
  try { await pushApi.subscribe(sub); } catch (error) { await sub.unsubscribe(); throw error; }
}
export function usePushSettings(userId: string) {
  const [config, setConfig] = useState<{enabled: boolean; publicKey: string} | null>(null);
  const [active, setActive] = useState(false);
  const [busy, setBusy] = useState(true);
  const [message, setMessage] = useState<keyof typeof copy.sv | null>(null);
  const [attempt, setAttempt] = useState(0);
  const supported = supportedPush();
  const key = 'taxora-push-opt-in:' + userId;
  const [permission, setPermission] = useState<NotificationPermission>(() => supported ? Notification.permission : 'default');
  useEffect(() => {
    if (!supported) { setBusy(false); return; }
    let alive = true;
    setBusy(true); setMessage(null);
    (async () => {
      const cfg = await pushApi.config();
      if (!alive) return;
      setConfig(cfg); setPermission(Notification.permission);
      if (!cfg.enabled) return;
      const sub = await (await navigator.serviceWorker.getRegistration('/'))?.pushManager.getSubscription();
      const subscribed = sub ? (await pushApi.status(sub.endpoint)).subscribed : false;
      if (!alive) return;
      if (subscribed && Notification.permission === 'granted') {
        preference(key, true); setActive(true);
      } else {
        setActive(false);
        // Logout removes the subscription. Restore only this account's explicit
        // previous opt-in, and never request browser permission automatically.
        if (preference(key) && Notification.permission === 'granted') {
          await subscribe(cfg.publicKey);
          if (alive) setActive(true);
        }
      }
    })().catch(() => { if (alive) setMessage('loadError'); })
      .finally(() => { if (alive) setBusy(false); });
    return () => { alive = false; };
  }, [supported, key, attempt]);
  const toggle = async (): Promise<boolean> => {
    if (!supported || !config?.enabled || busy) return false;
    setBusy(true); setMessage(null);
    try {
      if (active) {
        const sub = await (await pushRegistration()).pushManager.getSubscription();
        if (sub) { await pushApi.unsubscribe(sub.endpoint); await sub.unsubscribe(); }
        preference(key, false); setActive(false); setMessage('inactive');
        return false;
      }
      // Must execute directly in the click handler, before awaiting anything else.
      const granted = await Notification.requestPermission();
      setPermission(granted);
      if (granted !== 'granted') { setMessage(granted === 'denied' ? 'blocked' : 'denied'); return false; }
      await subscribe(config.publicKey);
      preference(key, true); setActive(true); setMessage('active');
      return true;
    } catch { setMessage('error'); return false; }
    finally { setBusy(false); }
  };
  return { supported, active, busy, permission, config, message, toggle, retry: () => setAttempt(n => n + 1) };
}
export function PushSettings({ state, language = 'sv', onboarding = false, onEnabled, audience = 'taxi' }: {
  state: ReturnType<typeof usePushSettings>; language?: Language; onboarding?: boolean; onEnabled?: () => void; audience?: 'taxi' | 'agency';
}) {
  const t = copy[language];
  const { supported, active, busy, permission, config, message, toggle, retry } = state;
  return <section className={onboarding ? 'taxora-push-onboarding-controls' : 'portal-panel'} aria-label={t.title}>
    {!onboarding && <><h2>{t.title}</h2><p>{audience==='agency'?'Få valda kundhändelser även när Taxora är stängd.':t.intro}</p></>}
    {!supported ? <><p>{t.unsupported}</p><InstallAppButton/></> :
      permission === 'denied' && !active ? <><p role="status">{t.blocked}</p><button type="button" className="portal-minor-action" disabled={busy} onClick={retry}>{t.retry}</button></> :
      config?.enabled ? <button type="button" className={onboarding ? 'button button-primary taxora-onboarding-submit' : 'portal-minor-action'} disabled={busy} onClick={async () => { if (await toggle()) onEnabled?.(); }}>{busy ? t.loading : active ? t.disable : t.activate}</button> :
      <p>{busy ? t.loading : t.unavailable}</p>}
    {active && !message && <p role="status">{t.active}</p>}
    {message && !(message === 'blocked' && permission === 'denied') && <p role="status">{t[message]}</p>}
    {message === 'loadError' && permission !== 'denied' && <button type="button" className="portal-minor-action" disabled={busy} onClick={retry}>{t.retry}</button>}
  </section>;
}
