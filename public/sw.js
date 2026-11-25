// Taxora is an online accounting app. Never cache authenticated responses,
// documents, navigation HTML, login codes or API requests in the service worker.
self.addEventListener('install', () => self.skipWaiting());
self.addEventListener('activate', event => event.waitUntil(self.clients.claim()));
self.addEventListener('fetch', event => {
  const request = event.request;
  const url = new URL(request.url);
  if (request.method !== 'GET' || request.mode !== 'navigate' ||
      url.origin !== self.location.origin ||
      !['/', '/portal', '/app/foretag', '/app/byra'].includes(url.pathname)) return;
  event.respondWith(fetch(request, { cache: 'no-store' }).catch(() => new Response(
    '<!doctype html><html lang="sv"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>Taxora – Ingen anslutning</title><style>body{font:16px system-ui;color:#0C2344;background:#fff;max-width:32rem;margin:15vh auto;padding:24px}button{background:#0C2344;color:#fff;border:0;padding:14px 24px;border-radius:6px;font:inherit}</style><h1>Ingen internetanslutning</h1><p>Taxora behöver internet för att visa dina bokföringsunderlag. Anslut till internet och försök igen.</p><button onclick="location.reload()">Försök igen</button></html>',
    { status: 503, headers: { 'Content-Type': 'text/html; charset=utf-8', 'Cache-Control': 'no-store' } }
  )));
});

const PUSH_WORKER_VERSION = 'monthly-2';
self.addEventListener('message', event => {
  if (event.data === 'taxora-push-version') event.ports[0]?.postMessage(PUSH_WORKER_VERSION);
});
// Only the agency name and period are shown, never amounts or document details.
self.addEventListener('push', event => {
  let payload = {};
  let state = 'missing';
  if (event.data) {
    try {
      let parsed = event.data.json();
      if (typeof parsed === 'string') parsed = JSON.parse(parsed);
      if (parsed && typeof parsed === 'object') {
        payload = parsed;
        state = 'object';
      } else state = 'legacy';
    } catch { state = 'invalid'; }
  }
  const month = typeof payload.month === 'string' && /^\d{4}-(0[1-9]|1[0-2])$/.test(payload.month) ? payload.month : '';
  const agency = typeof payload.agencyName === 'string' ? payload.agencyName.trim().slice(0, 160) : '';
  const label = month && typeof payload.monthLabel === 'string' ? payload.monthLabel.slice(0, 30) : '';
  if (agency && label) state = 'monthly';
  const notification = self.registration.showNotification(agency ? 'Påminnelse från ' + agency : 'Taxora', {
    body: label ? 'Månadsrapport för ' + label + ' saknas. Öppna Taxora för att komplettera.' :
      'Du har en påminnelse från din redovisningsbyrå. Öppna Taxora för att se mer.',
    icon: '/taxora-192.png', tag: 'agency-reminder-' + (month || 'general'),
    data: { month }
  });
  // Staging-only, non-identifying diagnostic; never log agency names or payloads.
  const diagnostic = self.location.hostname === 'taxora-web-api-staging.up.railway.app'
    ? fetch('/api/health?pushWorker=monthly-2&pushState=' + state, { cache: 'no-store', credentials: 'omit' }).catch(() => {})
    : Promise.resolve();
  event.waitUntil(Promise.all([notification, diagnostic]));
});
self.addEventListener('notificationclick', event => {
  event.notification.close();
  event.waitUntil(self.clients.openWindow('/app/foretag'));
});
