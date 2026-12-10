import { useState } from 'react'
import { Button, Card, ErrorState, Field, Input, Select } from '@/components/ui'
import { CompanyWizard } from '@/components/company-forms'
import { api, errorMessage, type RdoReference } from '@/lib/account-api'

type OnboardingLookup = {
  subscribers: { id: string; name: string; companyCount: number; companyLimit: number }[]
  rdos: RdoReference[]
}

export function VendorOnboarding() {
  const [lookup, setLookup] = useState<OnboardingLookup>()
  const [subscriber, setSubscriber] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [complete, setComplete] = useState(false)

  async function find(email: FormDataEntryValue | null) {
    setBusy(true)
    setLookup(undefined)
    setSubscriber('')
    setComplete(false)
    setError('')
    try { setLookup(await api<OnboardingLookup>('/vendor/onboarding/lookup', 'POST', { email })) }
    catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }

  return <>
    <Card className="workspace-card">
      <h2>Client company setup</h2>
      <form className="workspace-form" onSubmit={event => {
        event.preventDefault()
        void find(new FormData(event.currentTarget).get('email'))
      }}>
        <Field id="onboarding-owner" label="Account owner email">
          <Input id="onboarding-owner" name="email" required type="email" maxLength={254} />
        </Field>
        <div><Button type="submit" disabled={busy}>Find subscriber</Button></div>
      </form>
      {error && <ErrorState>{error}</ErrorState>}
      {complete && <p role="status">Company file created. The account owner can now select it in eFiscal.</p>}
      {lookup && (lookup.subscribers.length ? <Field id="onboarding-subscriber" label="Subscriber">
        <Select id="onboarding-subscriber" value={subscriber} onChange={event => setSubscriber(event.target.value)}>
          <option value="">Select a subscriber</option>
          {lookup.subscribers.map(row => <option key={row.id} value={row.id} disabled={row.companyCount >= row.companyLimit}>
            {row.name} · {row.companyCount} of {row.companyLimit} companies
          </option>)}
        </Select>
      </Field> : <p>No active subscriber found for that verified owner.</p>)}
    </Card>
    {lookup && subscriber && <CompanyWizard key={subscriber} path={'/vendor/onboarding/' + subscriber} rdos={lookup.rdos}
      complete={async () => { setSubscriber(''); setLookup(undefined); setComplete(true) }} />}
  </>
}
