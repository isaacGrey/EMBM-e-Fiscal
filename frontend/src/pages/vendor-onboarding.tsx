import { useState } from 'react'
import { Button, Card, ErrorState, Field, Input, Select } from '@/components/ui'
import { CompanyWizard, type CreatedCompany } from '@/components/company-forms'
import { api, errorMessage, type RdoReference } from '@/lib/account-api'

type OnboardingLookup = {
  subscribers: { id: string; name: string; companyLimit: number; companies: CreatedCompany[] }[]
  rdos: RdoReference[]
}

export function VendorOnboarding() {
  const [lookup, setLookup] = useState<OnboardingLookup>()
  const [subscriber, setSubscriber] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [created, setCreated] = useState<{ subscriber: string; company: CreatedCompany }>()
  const [invitationCompany, setInvitationCompany] = useState('')

  async function find(email: string) {
    setBusy(true)
    setLookup(undefined)
    setSubscriber('')
    setCreated(undefined)
    setInvitationCompany('')
    setError('')
    try {
      setLookup(await api<OnboardingLookup>('/vendor/onboarding/lookup', 'POST', { email }))
    }
    catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }

  function companyCreated(company: CreatedCompany) {
    setLookup(previous => previous && {
      ...previous,
      subscribers: previous.subscribers.map(row => row.id === subscriber
        ? { ...row, companies: [...row.companies, company] }
        : row),
    })
    setCreated({ subscriber, company })
    setInvitationCompany(company.id)
  }

  const selected = lookup?.subscribers.find(row => row.id === subscriber)
  const newCompany = created?.subscriber === subscriber ? created.company : undefined
  return <>
    <Card className="workspace-card">
      <h2>Client company setup</h2>
      <form className="workspace-form" onSubmit={event => {
        event.preventDefault()
        void find(String(new FormData(event.currentTarget).get('email') ?? ''))
      }}>
        <Field id="onboarding-owner" label="Account owner email">
          <Input id="onboarding-owner" name="email" required type="email" maxLength={254} />
        </Field>
        <div><Button type="submit" disabled={busy}>Find subscriber</Button></div>
      </form>
      {error && <ErrorState>{error}</ErrorState>}
      {newCompany && <p role="status">Company file created. Invite the client administrator for {newCompany.registeredName} below.</p>}
      {lookup && (lookup.subscribers.length ? <Field id="onboarding-subscriber" label="Subscriber">
        <Select id="onboarding-subscriber" value={subscriber} onChange={event => {
          setSubscriber(event.target.value)
          setInvitationCompany('')
          setCreated(undefined)
        }}>
          <option value="">Select a subscriber</option>
          {lookup.subscribers.map(row => <option key={row.id} value={row.id}>
            {row.name} · {row.companies.length} of {row.companyLimit} companies
          </option>)}
        </Select>
      </Field> : <p>No active subscriber found for that verified owner.</p>)}
    </Card>
    {selected && selected.companies.length > 0 && <InviteAdministrator key={'invite-' + subscriber}
      subscriber={subscriber} companies={selected.companies} companyId={invitationCompany || (selected.companies.length === 1 ? selected.companies[0].id : '')}
      selectCompany={setInvitationCompany} />}
    {lookup && selected && selected.companies.length < selected.companyLimit && (newCompany
      ? <Button type="button" variant="light" onClick={() => setCreated(undefined)}>Set up another company</Button>
      : <CompanyWizard key={'company-' + subscriber} path={'/vendor/onboarding/' + subscriber} rdos={lookup.rdos} complete={companyCreated} />)}
  </>
}

function InviteAdministrator({ subscriber, companies, companyId, selectCompany }: {
  subscriber: string; companies: CreatedCompany[]; companyId: string; selectCompany: (id: string) => void
}) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [sent, setSent] = useState(false)
  async function invite(data: FormData) {
    setBusy(true); setError(''); setSent(false)
    try {
      await api('/vendor/onboarding/' + subscriber + '/companies/' + data.get('company') + '/invitations', 'POST', { email: data.get('email') })
      setSent(true)
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }
  return <Card className="workspace-card"><h2>Invite the client administrator</h2>
    <p>The invitation gives the recipient administrator access to the selected company for setup.</p>
    <form className="workspace-form" onSubmit={event => { event.preventDefault(); void invite(new FormData(event.currentTarget)) }}>
      <Field id="invite-company" label="Company for invitation"><Select id="invite-company" name="company"
        value={companyId} onChange={event => selectCompany(event.target.value)} required>
        <option value="">Select a company</option>
        {companies.map(company => <option value={company.id} key={company.id}>{company.code} · {company.registeredName}</option>)}
      </Select></Field>
      <Field id="invite-administrator" label="Client administrator email"><Input id="invite-administrator" name="email" type="email" maxLength={254} required /></Field>
      <Button type="submit" disabled={busy}>Send setup invitation</Button>
    </form>
    {sent && <p role="status">Setup invitation created.</p>}
    {error && <ErrorState>{error}</ErrorState>}
  </Card>
}
