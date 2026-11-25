import { useEffect, useState } from 'react';
import { pushApi, pushRegistration, supportedPush } from './pushApi';

function decodeKey(key: string) {
  return Uint8Array.from(atob(key.replace(/-/g, '+').replace(/_/g, '/').padEnd(Math.ceil(key.length / 4) * 4, '=')), c => c.charCodeAt(0));
}
export function PushSettings() {
  const [config, setConfig] = useState<{enabled: boolean; publicKey: string} | null>(null);
  const [active, setActive] = useState(false);
  const [busy, setBusy] = useState(true);
  const [message, setMessage] = useState('');
  const [workerVersion, setWorkerVersion] = useState('kontrolleras');
  const supported = supportedPush();
  useEffect(() => {
    if (!supported) { setBusy(false); return; }
    let alive = true;
    (async () => {
      const cfg = await pushApi.config();
      if (alive) setConfig(cfg);
      if (!cfg.enabled) return;
      const sub = await (await navigator.serviceWorker.getRegistration('/'))?.pushManager.getSubscription();
      if (sub) {
        const status = await pushApi.status(sub.endpoint);
        if (alive) setActive(status.subscribed);
      }
    })().catch(() => { if (alive) setMessage('Notisinställningarna kunde inte hämtas.'); })
      .finally(() => { if (alive) setBusy(false); });
    return () => { alive = false; };
  }, [supported]);
  useEffect(() => {
    if (!supported || location.hostname !== 'taxora-web-api-staging.up.railway.app') return;
    let alive = true;
    let timer: number | undefined;
    let port: MessagePort | undefined;
    const check = async () => {
      window.clearTimeout(timer);
      port?.close();
      const worker = (await navigator.serviceWorker.getRegistration('/'))?.active;
      if (!alive || !worker) return;
      const channel = new MessageChannel();
      port = channel.port1;
      port.onmessage = event => {
        if (alive && event.data === 'monthly-2') setWorkerVersion('monthly-2');
        window.clearTimeout(timer);
        channel.port1.close();
      };
      timer = window.setTimeout(() => { if (alive) setWorkerVersion('äldre eller ej verifierad'); channel.port1.close(); }, 1500);
      worker.postMessage('taxora-push-version', [channel.port2]);
    };
    const refresh = () => { void check().catch(() => { if (alive) setWorkerVersion('ej verifierad'); }); };
    refresh();
    navigator.serviceWorker.addEventListener('controllerchange', refresh);
    return () => { alive = false; window.clearTimeout(timer); port?.close(); navigator.serviceWorker.removeEventListener('controllerchange', refresh); };
  }, [supported]);
  const toggle = async () => {
    setBusy(true); setMessage('');
    try {
      if (!active && await Notification.requestPermission() !== 'granted')
        throw new Error('Tillåt notiser i webbläsarens inställningar för att fortsätta.');
      const registration = await pushRegistration();
      let sub = await registration.pushManager.getSubscription();
      if (active) {
        if (sub) { await pushApi.unsubscribe(sub.endpoint); await sub.unsubscribe(); }
        setActive(false); setMessage('Notiser är avstängda på den här enheten.');
      } else {
        if (sub) { await sub.unsubscribe(); sub = null; }
        sub = await registration.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: decodeKey(config!.publicKey) });
        try { await pushApi.subscribe(sub); } catch (error) { await sub.unsubscribe(); throw error; }
        setActive(true); setMessage('Notiser är aktiverade på den här enheten.');
      }
    } catch (error) { setMessage(error instanceof Error ? error.message : 'Notiser kunde inte uppdateras.'); }
    finally { setBusy(false); }
  };
  return <section className="portal-panel" aria-label="Notiser">
    <h2>Notiser</h2>
    <p>Få påminnelser från din redovisningsbyrå även när Taxora är stängd.</p>
    {!supported ? <p>Notiser kräver en webbläsare som stöder Web Push. På iPhone öppnar du Taxora från hemskärmen.</p> :
      config?.enabled ? <button type="button" className="portal-minor-action" disabled={busy} onClick={() => void toggle()}>{active ? 'Stäng av notiser' : 'Aktivera notiser'}</button> :
      <p>{busy ? 'Kontrollerar notisstöd …' : 'Notiser är ännu inte tillgängliga.'}</p>}
    {message && <p role="status">{message}</p>}
    {supported && location.hostname === 'taxora-web-api-staging.up.railway.app' && <small>Notisversion: {workerVersion}</small>}
  </section>;
}
