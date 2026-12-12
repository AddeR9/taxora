import React from 'react';
import ReactDOM from 'react-dom/client';
import '@/app/styles.css';
import '@/features/push/pwaInstall';

// Staging bundles are intentionally isolated from the authenticated portal:
// no request to /api/auth/me, no login form and no live Åkarnet calls.
const stagingPreview = import.meta.env.VITE_TAXORA_STAGING_PREVIEW === 'true';

const root = ReactDOM.createRoot(document.getElementById('root')!);

// Retired demo URL returns to the real, authenticated admin portal.
if (window.location.pathname.replace(/\/$/, '') === '/app/support-demo') {
  window.history.replaceState({}, '', '/app/admin');
}
if (stagingPreview) {
  document.title = 'Taxora – Testmiljö (endast demo)';
  const robots = document.createElement('meta');
  robots.name = 'robots';
  robots.content = 'noindex, nofollow';
  document.head.appendChild(robots);

  import('@/features/ledger-demo/StagingPreview').then(({ default: StagingPreview }) => {
    root.render(<React.StrictMode><StagingPreview /></React.StrictMode>);
  });
} else {
  import('@/app/App').then(({ default: App }) => {
    root.render(<React.StrictMode><App /></React.StrictMode>);
  });
}

// Register immediately and explicitly refresh the existing worker on foreground.
// Do not unregister it: that would also risk losing the push subscription.
if (import.meta.env.PROD && !stagingPreview && 'serviceWorker' in navigator) {
  const registration = navigator.serviceWorker.register('/sw.js?rev=monthly-2', { scope: '/', updateViaCache: 'none' });
  let updating = false;
  let lastCheck = 0;
  const updateWorker = async () => {
    if (updating || Date.now() - lastCheck < 5000) return;
    updating = true;
    lastCheck = Date.now();
    try {
      await (await registration).update();
    } catch (error) {
      console.warn('Taxora PWA update failed', error);
    } finally {
      updating = false;
    }
  };
  void updateWorker();
  document.addEventListener('visibilitychange', () => {
    if (document.visibilityState === 'visible') void updateWorker();
  });
  window.addEventListener('pageshow', () => void updateWorker());
  window.addEventListener('online', () => void updateWorker());
}
