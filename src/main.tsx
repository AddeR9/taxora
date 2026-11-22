import React from 'react';
import ReactDOM from 'react-dom/client';
import './styles.css';

// Staging bundles are intentionally isolated from the authenticated portal:
// no request to /api/auth/me, no login form and no live Åkarnet calls.
const stagingPreview = import.meta.env.VITE_TAXORA_STAGING_PREVIEW === 'true';

const root = ReactDOM.createRoot(document.getElementById('root')!);

if (stagingPreview) {
  document.title = 'Taxora – Testmiljö (endast demo)';
  const robots = document.createElement('meta');
  robots.name = 'robots';
  robots.content = 'noindex, nofollow';
  document.head.appendChild(robots);

  import('./StagingPreview').then(({ default: StagingPreview }) => {
    root.render(<React.StrictMode><StagingPreview /></React.StrictMode>);
  });
} else {
  import('./App').then(({ default: App }) => {
    root.render(<React.StrictMode><App /></React.StrictMode>);
  });
}
