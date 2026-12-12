import { useState, type FormEvent } from 'react'
import { Link } from 'react-router-dom'
import { PageIntro } from '@/components/public-content'
import { Button, Card, ErrorState, Field, Input, Select } from '@/components/ui'
import { api, errorMessage } from '@/lib/account-api'

export function ConnectionRequest() {
  const [pending, setPending] = useState(false)
  const [reference, setReference] = useState('')
  const [error, setError] = useState('')

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (pending) return
    const data = new FormData(event.currentTarget)
    setPending(true)
    setError('')
    try {
      const result = await api<{ reference: string }>('/connection-requests', 'POST', {
        ...Object.fromEntries(data), contactConsent: data.has('contactConsent'),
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
                <Field id="request-company" label="Company name"><Input id="request-company" name="companyName" maxLength={150} autoComplete="organization" required /></Field>
                <Field id="request-name" label="Contact name"><Input id="request-name" name="contactName" maxLength={100} autoComplete="name" required /></Field>
                <Field id="request-email" label="Business email"><Input id="request-email" type="email" name="email" maxLength={254} autoComplete="email" required /></Field>
                <Field id="request-phone" label="Contact number"><Input id="request-phone" type="tel" name="phone" maxLength={30} autoComplete="tel" required /></Field>
              </div>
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
                I agree that EMBM Services OPC may use these details to contact me about this request.</label>
              {error && <ErrorState>{error}</ErrorState>}
              <div><Button type="submit">{pending ? 'Submitting…' : 'Submit connection request'}</Button></div>
            </fieldset>
          </form>
        </>}
        <Link className="text-link section-link" to="/sign-in">Already have access? Sign in</Link>
      </Card>
    </div></section>
  </main>
}
