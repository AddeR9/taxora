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

// Only the agency name and period are shown, never amounts or document details.
self.addEventListener('push', event => {
  let payload = {};
  if (event.data) {
    try {
      let parsed = event.data.json();
      if (typeof parsed === 'string') parsed = JSON.parse(parsed);
      if (parsed && typeof parsed === 'object') {
        payload = parsed;
      }
    } catch { /* legacy or malformed payload: show generic reminder */ }
  }
  if (payload.type === 'review_complete') {
    event.waitUntil(self.registration.showNotification('Ditt underlag är granskat', {
      body: 'Öppna Taxora för att se uppdateringen.',
      icon: '/taxora-192.png', tag: 'review-' + String(payload.noticeId || 'notice').slice(0,40)
    }));
    return;
  }
  if (payload.type === 'placement_ready') {
    event.waitUntil(self.registration.showNotification('Underlag väntar på ditt godkännande', {
      body: 'Taxora har placerat underlag åt dig. Öppna Taxora och godkänn.',
      icon: '/taxora-192.png', tag: 'placement-ready'
    }));
    return;
  }
  if (payload.type === 'action_needed') {
    event.waitUntil(self.registration.showNotification('Taxora behöver en ny fil från dig', {
      body: 'Öppna Taxora för att se vad som behövs.',
      icon: '/taxora-192.png', tag: 'action-needed'
    }));
    return;
  }
  if (payload.type === 'agency_notice') {
    const title = payload.kind === 'request' ? 'Ny kundförfrågan' : payload.kind === 'report' ? 'Ny månadsrapport' : 'Nya bokföringsunderlag';
    event.waitUntil(self.registration.showNotification(title, {
      body: 'Öppna Taxora för att se händelsen i byråportalen.',
      icon: '/taxora-192.png', tag: 'agency-' + String(payload.groupKey || 'notice').slice(0,128),
      data: { agency: true }
    }));
    return;
  }
  const month = typeof payload.month === 'string' && /^\d{4}-(0[1-9]|1[0-2])$/.test(payload.month) ? payload.month : '';
  const agency = typeof payload.agencyName === 'string' ? payload.agencyName.trim().slice(0, 160) : '';
  const label = month && typeof payload.monthLabel === 'string' ? payload.monthLabel.slice(0, 30) : '';
  const notification = self.registration.showNotification(agency ? 'Påminnelse från ' + agency : 'Taxora', {
    body: label ? 'Månadsrapport för ' + label + ' saknas. Öppna Taxora för att komplettera.' :
      'Du har en påminnelse från din redovisningsbyrå. Öppna Taxora för att se mer.',
    icon: '/taxora-192.png', tag: 'agency-reminder-' + (month || 'general'),
    data: { month }
  });
  event.waitUntil(notification);
});
self.addEventListener('notificationclick', event => {
  event.notification.close();
  event.waitUntil(self.clients.openWindow(event.notification.data?.agency ? '/app/byra?notices=1' : '/app/foretag'));
});
