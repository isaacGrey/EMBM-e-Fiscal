import { ArrowDown, ArrowRight, LockKeyhole } from 'lucide-react'
import { Link } from 'react-router-dom'
import { WorkspacePreview } from '@/components/workspace-preview'
import { Button } from '@/components/ui'
import { FeatureCards, FrequentlyAskedQuestions, IntegrationCards, SectionIntro } from '@/components/public-content'

export function Home() {
  return <main id="main-content" className="public-home">
    <section className="hero" aria-labelledby="hero-title">
      <div className="container hero-grid">
        <div className="hero-copy">
          <span className="hero-kicker"><i /> Invoice. Integrate. Comply.</span>
          <h1 id="hero-title">Electronic Invoicing, <em>Built for the Philippines.</em></h1>
          <p>Issue and email sales invoices, manage credit memos, and connect your accounting software.</p>
          <div className="hero-actions"><Button asChild><Link to="/request-connection">Request a connection <ArrowRight size={18} /></Link></Button>
            <Button variant="secondary" asChild><a href="#product">Explore e-Invoicing <ArrowDown size={15} /></a></Button></div>
        </div>
        <WorkspacePreview />
      </div>
    </section>
    <section className="section" id="product"><div className="container">
      <SectionIntro label="FEATURES" title="Manage sales documents in one workspace." />
      <FeatureCards compact />
      <div className="home-section-links">
        <Link className="text-link" to="/features">Explore features <ArrowRight size={16} /></Link>
        <Link className="text-link" to="/how-it-works">See how it works <ArrowRight size={16} /></Link>
      </div>
    </div></section>

    <section className="section section-tint" id="integrations"><div className="container">
      <SectionIntro label="INTEGRATIONS" title="Accounting and e-commerce connections" />
      <IntegrationCards />
      <Link className="text-link section-link" to="/integrations">View the integration catalog <ArrowRight size={16} /></Link>
    </div></section>

    <section className="section" id="resources"><div className="container faq-grid">
      <div><SectionIntro label="RESOURCES" title="Frequently asked questions" />
        <p className="compliance-note" id="compliance"><LockKeyhole size={18} /> Live BIR transmission is disabled pending formal authorization.</p>
      </div>
      <div><FrequentlyAskedQuestions />
        <Link className="text-link section-link" to="/faq">View all questions <ArrowRight size={16} /></Link></div>
    </div></section>

    <section className="closing"><div className="container closing-inner">
      <div><h2>Set up eFiscal for your business.</h2><p>Tell us what you need and the EMBM eFiscal team will follow up by email.</p></div>
      <Button asChild><Link to="/request-connection">Request a connection <ArrowRight size={17} /></Link></Button>
    </div></section>
  </main>
}
