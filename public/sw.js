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

// Only a fixed, privacy-preserving notification is shown on the lock screen.
self.addEventListener('push', event => {
  event.waitUntil(self.registration.showNotification('Taxora', {
    body: 'Du har en påminnelse från din redovisningsbyrå. Öppna Taxora för att se mer.',
    icon: '/taxora-192.png', tag: 'agency-reminder'
  }));
});
self.addEventListener('notificationclick', event => {
  event.notification.close();
  event.waitUntil(self.clients.openWindow('/app/foretag'));
});
