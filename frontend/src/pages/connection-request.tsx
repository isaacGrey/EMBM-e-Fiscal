import { useState, type FormEvent } from 'react'
import { Link } from 'react-router-dom'
import { PageIntro } from '@/components/public-content'
import { CompanyLogoField, type CompanyLogo } from '@/components/company-logo-field'
import { Button, Card, ErrorState, Field, Input, Select } from '@/components/ui'
import { api, errorMessage } from '@/lib/account-api'

export function ConnectionRequest() {
  const [pending, setPending] = useState(false)
  const [reference, setReference] = useState('')
  const [error, setError] = useState('')
  const [logo, setLogo] = useState<CompanyLogo | null>(null)
  const [logoBlocked, setLogoBlocked] = useState(false)

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (pending || logoBlocked) return
    const data = new FormData(event.currentTarget)
    setPending(true)
    setError('')
    try {
      const fields = Object.fromEntries(data)
      const { address, tin, vatStatus, rdoCode, registrationDetails, businessClassification, tradeName, ...contact } = fields
      const result = await api<{ reference: string }>('/connection-requests', 'POST', {
        ...contact, contactConsent: data.has('contactConsent'),
        profile: { address, tin, vatStatus, rdoCode, registrationDetails, businessClassification, tradeName, logo: logo?.dataUrl ?? null },
      })
      setReference(result.reference)
    } catch (failure) {
      setError(errorMessage(failure))
    } finally {
      setPending(false)
    }
  }

  return <main id="main-content">
    <PageIntro label="EMBM EFISCAL" title="Request a connection">
      Tell us about your business and how you plan to use eFiscal. The EMBM eFiscal team will contact you by email to review setup and create your company file.
    </PageIntro>
    <section className="section"><div className="container reading-width">
      <Card className="registration-card">
        {reference ? <div role="status">
          <h2>Request received</h2>
          <p>We’ll contact you at the email address you provided.</p>
          <p>Request reference <strong>{reference}</strong></p>
        </div> : <>
          <h2>Business and contact details</h2>
          <form className="support-form" onSubmit={event => void submit(event)}>
            <fieldset className="support-form" disabled={pending}>
              <div className="form-grid">
                <Field id="request-company" label="Registered business name"><Input id="request-company" name="companyName" maxLength={150} autoComplete="organization" required /></Field>
                <Field id="request-name" label="Contact name"><Input id="request-name" name="contactName" maxLength={100} autoComplete="name" required /></Field>
                <Field id="request-email" label="Business email"><Input id="request-email" type="email" name="email" maxLength={254} autoComplete="email" required /></Field>
                <Field id="request-phone" label="Contact number"><Input id="request-phone" type="tel" name="phone" maxLength={30} autoComplete="tel" required /></Field>
              </div>
              <h3>Company registration</h3>
              <Field id="request-address" label="Full registered business address">
                <textarea className="control" id="request-address" name="address" rows={3} maxLength={300} autoComplete="street-address" required />
              </Field>
              <div className="form-grid">
                <Field id="request-tin" label="Registered TIN"><Input id="request-tin" name="tin" maxLength={16}
                  pattern="[0-9]{3}-?[0-9]{3}-?[0-9]{3}(-?[0-9]{3})?" autoComplete="off" required /></Field>
                <Field id="request-rdo" label="Registered RDO code"><Input id="request-rdo" name="rdoCode" maxLength={4}
                  pattern="[0-9]{3}[A-Za-z]?" required /></Field>
                <Field id="request-vat" label="VAT registration status"><Select id="request-vat" name="vatStatus" defaultValue="" required>
                  <option value="">Choose a status</option><option value="VAT">VAT registered</option>
                  <option value="NonVAT">Non-VAT</option><option value="Exempt">Exempt</option>
                </Select></Field>
                <Field id="request-classification" label="Business classification"><Input id="request-classification" name="businessClassification"
                  maxLength={60} placeholder="Corporation or sole proprietor" required /></Field>
                <Field id="request-trade-name" label="Trade name (optional)"><Input id="request-trade-name" name="tradeName" maxLength={150} /></Field>
              </div>
              <Field id="request-reg" label="BIR registration details">
                <textarea className="control" id="request-reg" name="registrationDetails" rows={2} maxLength={500}
                  placeholder="Registration reference and applicable branch details" required />
              </Field>
              <CompanyLogoField id="request-logo" label="Company logo (PNG, optional)" logo={logo} onChange={setLogo} onBlocked={setLogoBlocked} />
              <Field id="request-connection" label="Connection type">
                <Select id="request-connection" name="connection" required defaultValue="">
                  <option value="">Choose how you’ll use eFiscal</option>
                  <option>AccountingSuite / 1C</option><option>Other accounting software</option>
                  <option>E-commerce</option><option>Standalone eFiscal</option>
                </Select>
              </Field>
              <Field id="request-notes" label="Setup notes (optional)">
                <textarea id="request-notes" className="control" name="notes" maxLength={1000} rows={4} aria-describedby="request-notes-help" />
                <small id="request-notes-help">Keep passwords, taxpayer IDs, and invoice data private.</small>
              </Field>
              <label className="check-row"><input type="checkbox" name="contactConsent" required />
                I agree that EMBM Services OPC may use these details to contact me and set up my company file.</label>
              {error && <ErrorState>{error}</ErrorState>}
              <div><Button type="submit" disabled={logoBlocked}>{pending ? 'Submitting…' : 'Submit connection request'}</Button></div>
            </fieldset>
          </form>
        </>}
        <Link className="text-link section-link" to="/sign-in">Already have access? Sign in</Link>
      </Card>
    </div></section>
  </main>
}
