import { useEffect, useState } from 'react';
import type { ReactNode } from 'react';
import { AuthDialog } from '@/features/auth/AuthDialog';
import { Portal } from '@/features/customer-portal/Portal';
import { AgencyPortal } from '@/features/agency-portal/AgencyPortal';
import { AdminAccess } from '@/features/admin/AdminAccess';
import { AccountOnboarding } from '@/features/onboarding/AccountOnboarding';
import { agencyApi } from '@/features/agency-portal/agencyApi';
import { loadMe } from '@/features/auth/authApi';
import type { AuthUser } from '@/features/auth/authApi';
import stockholmTaxi from '@/shared/assets/taxora-taxi-stockholm.webp';

type IconName = 'stack' | 'file' | 'send' | 'calendar' | 'user' | 'arrow' | 'close' | 'menu' | 'check';
type Dialog = 'trial' | 'login' | null;

function Icon({ name, size = 32, className = '' }: { name: IconName; size?: number; className?: string }) {
  const paths: Record<IconName, ReactNode> = {
    stack: <><path d="m3 9 9-6 9 6-9 6-9-6Z"/><path d="m3 15 9 6 9-6"/></>,
    file: <><path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8Z"/><path d="M14 2v6h6M8 13h8M8 17h6"/></>,
    send: <><path d="m22 2-7 20-4-9-9-4 20-7Z"/><path d="M11 13 22 2"/></>,
    calendar: <><rect x="3" y="5" width="18" height="16" rx="2"/><path d="M16 3v4M8 3v4M3 10h18"/></>,
    user: <><circle cx="12" cy="8" r="4"/><path d="M4 21v-2a8 8 0 0 1 16 0v2"/></>,
    arrow: <><path d="M4 12h16m-7-7 7 7-7 7"/></>,
    close: <><path d="M18 6 6 18M6 6l12 12"/></>,
    menu: <><path d="M4 6h16M4 12h16M4 18h16"/></>,
    check: <><path d="m5 12 4 4L19 6"/></>,
  };
  return <svg className={className} xmlns="http://www.w3.org/2000/svg" width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.85" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">{paths[name]}</svg>;
}

function Logo({ home = "#start" }: { home?: string }) {
  return (
    <a href={home} className="logo" aria-label="Taxora – startsida">
      <svg className="logo-mark" viewBox="0 0 86 64" aria-hidden="true" fill="none" strokeWidth="26" strokeLinecap="round">
        <path d="M13 51 L34 13" stroke="currentColor" />
        <path d="M51 51 L72 13" stroke="#F6C844" />
      </svg>
      <span>Taxora</span>
    </a>
  );
}

const features: { icon: IconName; title: string; text: string }[] = [
  { icon: 'stack', title: 'Hämta underlag', text: 'Automatisk hämtning från anslutna tjänster.' },
  { icon: 'file', title: 'Sammanställ', text: 'Rapporter per månad, bil och förare.' },
  { icon: 'send', title: 'Skicka vidare', text: 'Förbered underlag till din redovisningsbyrå.' },
  { icon: 'calendar', title: 'Håll koll', text: 'Få en notis när månadens underlag är klart.' },
];

function App() {
  const [mobileNav, setMobileNav] = useState(false);
  const [dialog, setDialog] = useState<Dialog>(null);
  const [user, setUser] = useState<AuthUser | null>(null);
  const [authLoading, setAuthLoading] = useState(true);
  const [route, setRoute] = useState(window.location.pathname);
  const [authNotice, setAuthNotice] = useState('');
  const [preferredPortal, setPreferredPortal] = useState('/app/foretag');
  const adminRoute = route === '/app/admin';
  const accountRoute = adminRoute || route === '/portal' || route === '/app/foretag' || route === '/app/byra';

  useEffect(() => {
    const onPopState = () => setRoute(window.location.pathname);
    window.addEventListener('popstate', onPopState);
    const params = new URLSearchParams(window.location.search);
    const authError = params.get('auth');
    if (authError) {
      const messages: Record<string,string> = {
        'google-unavailable': 'Google-inloggning är ännu inte konfigurerad. Använd e-postkod.',
        'google-failed': 'Google-inloggningen avbröts eller misslyckades.',
        'google-unverified': 'Google kunde inte verifiera e-postadressen.',
        'google-link-required': 'Det finns redan ett konto med den adressen. Logga in med e-postkod och koppla Google i portalen.',
        'login-required': 'Logga in på Taxora först.'
      };
      setAuthNotice(messages[authError] ?? 'Inloggningen kunde inte slutföras.');
      setDialog('login');
      window.history.replaceState({}, '', '/');
    }
    loadMe().then(async (found) => {
      setUser(found);
      if (!found) {
        if (['/portal', '/app/foretag', '/app/byra', '/app/admin'].includes(window.location.pathname)) setDialog('login');
        return;
      }
      // A verified agency membership chooses the default portal; never infer a role from email.
      const firms = await agencyApi.mine().catch(() => []);
      const home = firms.length > 0 ? '/app/byra' : '/app/foretag';
      setPreferredPortal(home);
      if (window.location.pathname === '/portal') {
        window.history.replaceState({}, '', home);
        setRoute(home);
      }
    }).catch(() => {}).finally(() => setAuthLoading(false));
    return () => window.removeEventListener('popstate', onPopState);
  }, []);

  const navigate = (path: string) => {
    window.history.pushState({}, '', path);
    setRoute(path);
    window.scrollTo({ top: 0 });
  };

  const onSignedIn = async (signedIn: AuthUser) => {
    setAuthLoading(true);
    setUser(signedIn);
    setDialog(null);
    setAuthNotice('');
    const firms = await agencyApi.mine().catch(() => []);
    const home = firms.length > 0 ? '/app/byra' : '/app/foretag';
    setPreferredPortal(home);
    // Preserve an explicit choice of portal made before signing in.
    const intended = window.location.pathname;
    navigate(intended === '/app/admin' || intended === '/app/byra' || intended === '/app/foretag' ? intended : home);
    setAuthLoading(false);
  };


  useEffect(() => {
    if (!dialog) return;
    const previous = document.body.style.overflow;
    document.body.style.overflow = 'hidden';
    const onKeyDown = (e: KeyboardEvent) => { if (e.key === 'Escape') setDialog(null); };
    document.addEventListener('keydown', onKeyDown);
    return () => { document.body.style.overflow = previous; document.removeEventListener('keydown', onKeyDown); };
  }, [dialog]);

  const closeNav = () => setMobileNav(false);
  const startTrial = () => { if (user) navigate(preferredPortal); else setDialog('trial'); };

  if (accountRoute && authLoading) {
    return <div className="portal-shell"><div className="portal-main">Öppnar Taxora…</div></div>;
  }
  if (adminRoute && user) {
    return <AdminAccess key={user.id} userId={user.id} brand={<Logo home="/" />} onLogout={() => { setUser(null); setPreferredPortal('/app/foretag'); navigate('/app/admin'); setDialog('login'); }} />;
  }
  if (adminRoute) {
    return <div className="portal-shell"><main className="portal-main"><Logo home="/" /><h1>Taxora Admin</h1><p>Intern arbetsyta. Endast behöriga administratörer.</p><button className="login-button" type="button" onClick={() => setDialog('login')}>Logga in</button>{dialog && <AuthDialog brand={<Logo home="/" />} title="Logga in på Taxora Admin" notice={authNotice} onClose={() => setDialog(null)} onSuccess={onSignedIn} />}</main></div>;
  }
  if (accountRoute && user) {
    const signOut = () => { setUser(null); setPreferredPortal('/app/foretag'); navigate('/'); };
    const isAgency = route === '/app/byra' || (route === '/portal' && preferredPortal === '/app/byra');
    return <AccountOnboarding key={user.id + (isAgency ? ':agency' : ':taxi')} brand={<Logo home="/" />}
      portal={isAgency ? 'agency' : 'taxi'} userId={user.id} onLogout={signOut}>
      {profile => isAgency
        ? <AgencyPortal brand={<Logo home="/" />} user={user} onLogout={signOut} initialProfile={profile}/>
        : <Portal brand={<Logo home="/" />} user={user} onLogout={signOut} initialProfile={profile}/>}
    </AccountOnboarding>;
  }

  return (
    <>
      <header className="site-header" id="start">
        <div className="header-inner">
          <Logo />
          <p className="header-descriptor">Bokföringsunderlag för taxiföretag</p>
          <button className="mobile-menu-button" type="button" aria-label={mobileNav ? 'Stäng menyn' : 'Öppna menyn'} aria-expanded={mobileNav} onClick={() => setMobileNav(!mobileNav)}><Icon name={mobileNav ? 'close' : 'menu'} size={27} /></button>
          <nav className={`main-nav${mobileNav ? ' nav-open' : ''}`} aria-label="Huvudnavigation">
            <a href="#funktioner" onClick={closeNav}>Funktioner</a>
            <a href="#priser" onClick={closeNav}>Priser</a>
            <a href="#support" onClick={closeNav}>Support</a>
            <button type="button" className="login-button" onClick={() => { if (user) navigate(preferredPortal); else setDialog('login'); closeNav(); }}><Icon name="user" size={22}/> {user ? 'Mitt konto' : 'Logga in'}</button>
          </nav>
        </div>
      </header>

      <main>
        <section className="hero" aria-labelledby="hero-heading">
          <div className="hero-image" style={{ backgroundImage: `url(${stockholmTaxi})` }} aria-hidden="true" />
          <div className="hero-inner">
            <div className="hero-copy">
              <h1 id="hero-heading">Bokföringsunderlag<br className="desktop-break"/> för din taxiverksamhet</h1>
              <p>Taxora hämtar, sammanställer och förbereder dina underlag från Åkarnet, Uber och Bolt – automatiskt och månad för månad.</p>
              <div className="hero-actions">
                <button className="button button-primary" type="button" onClick={startTrial}>Prova första månaden gratis</button>
                <a className="button button-outline" href="#sa-fungerar-det">Se hur det fungerar <Icon name="arrow" size={23}/></a>
              </div>
            </div>
          </div>
        </section>

        <section className="feature-strip" aria-label="Taxoras viktigaste funktioner" id="funktioner">
          <div className="feature-grid">
            {features.map((feature) => (
              <article className="feature" key={feature.title}>
                <Icon name={feature.icon} size={47} className="feature-icon"/>
                <h2>{feature.title}</h2>
                <p>{feature.text}</p>
              </article>
            ))}
          </div>
        </section>

        <section className="section about-section" id="sa-fungerar-det">
          <div className="section-heading">
            <span className="eyebrow">Så fungerar Taxora</span>
            <h2>Mer tid bakom ratten. Mindre tid med administration.</h2>
            <p>Taxora utvecklas för att göra återkommande bokföringsunderlag enklare för både enbilsåkare och större åkerier.</p>
          </div>
          <div className="steps">
            <article><span className="step-index">01</span><h3>Anslut ditt konto</h3><p>Du godkänner åtkomst till relevanta rapporter från dina leverantörer.</p></article>
            <article><span className="step-index">02</span><h3>Vi sammanställer</h3><p>Rapporter hämtas in, organiseras och kontrolleras för vald period.</p></article>
            <article><span className="step-index">03</span><h3>Granska och dela</h3><p>Se månadens sammanställning och förbered underlaget för din redovisningsbyrå.</p></article>
          </div>
          <p className="development-note"><strong>Under utveckling:</strong> Den här sidan är en prototyp. Automatisk rapporthämtning och kontoanslutning är ännu inte aktiverade.</p>
        </section>

        <section className="section pricing-section" id="priser">
          <div className="pricing-inner">
            <div>
              <span className="eyebrow">Priser</span>
              <h2>En tydlig tjänst utan onödigt krångel.</h2>
              <p>Vi planerar en modell som fungerar för både mindre taxiföretag och flottor. Slutliga priser presenteras vid lanseringen.</p>
            </div>
            <div className="price-info">
              <span className="price-label">Planerat introduktionserbjudande</span>
              <strong>Första månaden gratis</strong>
              <p>Prova arbetsflödet innan du bestämmer dig.</p>
              <button className="button button-primary" type="button" onClick={startTrial}>Läs om lanseringen <Icon name="arrow" size={20}/></button>
            </div>
          </div>
        </section>

        <section className="section support-section" id="support">
          <div className="support-inner">
            <div>
              <span className="eyebrow">Support</span>
              <h2>Enkelt att förstå. Enkelt att använda.</h2>
              <p>Vårt mål är tydliga rapporter, säkra kontokopplingar och hjälp när den behövs.</p>
            </div>
            <div className="support-faq">
              <details><summary>Är Taxora ett bokföringsprogram?</summary><p>Nej. Taxora är tänkt att samla in och förbereda bokföringsunderlag. Den löpande bokföringen kan fortfarande göras i ditt befintliga ekonomisystem.</p></details>
              <details><summary>Fungerar tjänsten för flera taxibilar?</summary><p>Ja, stöd för flera bilar och förare ingår i vår produktplan. Funktionen är ännu inte lanserad.</p></details>
              <details><summary>Är Åkarnet-integrationen färdig?</summary><p>Inte ännu. Integrationen behöver testas och verifieras med riktiga rapporter innan vi kan erbjuda den som aktiv tjänst.</p></details>
            </div>
          </div>
        </section>
      </main>

      <footer className="footer">
        <div className="footer-inner"><Logo /><p>Taxora – bokföringsunderlag för taxiföretag.</p><a href="/app/byra">För redovisningsbyråer</a><span>© {new Date().getFullYear()} Taxora · Prototyp</span></div>
      </footer>

      {dialog && (
        <AuthDialog brand={<Logo />} title={dialog === 'trial' ? 'Kom igång med Taxora' : 'Logga in på Taxora'}
          notice={authNotice} onClose={() => { setDialog(null); setAuthNotice(''); }} onSuccess={onSignedIn} />
      )}
    </>
  );
}

export default App;
