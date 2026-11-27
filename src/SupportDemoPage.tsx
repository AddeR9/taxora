import { SupportWorkbench } from './SupportWorkbench';
import './admin-portal.css';
export function SupportDemoPage() {
  return <div className="taxora-admin">
    <header className="taxora-admin-header"><strong>Taxora</strong><span>Support · Förhandsversion</span><a href="/app/foretag">Till företagarportalen</a></header>
    <main style={{maxWidth: 1400, margin: '0 auto', padding: 18}}><h1>Granska underlag</h1><SupportWorkbench/></main>
  </div>;
}
