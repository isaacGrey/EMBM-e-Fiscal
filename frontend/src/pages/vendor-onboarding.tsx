import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { Badge, Button, Card, ErrorState, Field, Input, LoadingState, Select, Table } from '@/components/ui'
import { CompanyWizard, type CreatedCompany } from '@/components/company-forms'
import { api, errorMessage, manilaTimestamp, type RdoReference } from '@/lib/account-api'

type OnboardingLookup = {
  subscribers: { id: string; name: string; companyLimit: number; companies: CreatedCompany[] }[]
  rdos: RdoReference[]
}

export function VendorOnboarding({ invitationsOnly = false, canReview = false }: { invitationsOnly?: boolean; canReview?: boolean }) {
  const cache = useQueryClient()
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
    void cache.invalidateQueries({ queryKey: ['vendor-monitoring', 'companies'] })
    void cache.invalidateQueries({ queryKey: ['vendor-monitoring', 'overview'] })
  }

  const selected = lookup?.subscribers.find(row => row.id === subscriber)
  const newCompany = created?.subscriber === subscriber ? created.company : undefined
  const companyId = selected?.companies.find(company => company.id === invitationCompany)?.id
    ?? (selected?.companies.length === 1 ? selected.companies[0].id : '')
  return <>
    <Card className="workspace-card">
      <h2>{invitationsOnly ? 'Find the client company' : 'Client company setup'}</h2>
      {!invitationsOnly && <p>Find the verified Account Owner to set up the company, taxpayer registration and first branch.</p>}
      {canReview && !invitationsOnly && <Link className="text-link" to="/portal/vendor/taxpayer-review">Open taxpayer verification</Link>}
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
      {invitationsOnly && selected?.companies.length === 0 && <p>Create the client's company before inviting its administrator.{' '}
        <Link className="text-link" to="/portal/vendor/companies">Open company setup</Link></p>}
    </Card>
    {selected && selected.companies.length > 0 && <InviteAdministrator key={'invite-' + subscriber}
      subscriber={subscriber} companies={selected.companies} companyId={companyId}
      selectCompany={setInvitationCompany} showHistory={invitationsOnly} />}
    {!invitationsOnly && lookup && selected && selected.companies.length < selected.companyLimit && (newCompany
      ? <Button type="button" variant="light" onClick={() => setCreated(undefined)}>Set up another company</Button>
      : <CompanyWizard key={'company-' + subscriber} path={'/vendor/onboarding/' + subscriber} rdos={lookup.rdos} complete={companyCreated} />)}
  </>
}

type Invitation = { id: string; email: string; expiresAt: string; status: 'Accepted' | 'Pending' | 'Expired' }

function InviteAdministrator({ subscriber, companies, companyId, selectCompany, showHistory }: {
  subscriber: string; companies: CreatedCompany[]; companyId: string; selectCompany: (id: string) => void; showHistory: boolean
}) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [sent, setSent] = useState(false)
  const path = '/vendor/onboarding/' + subscriber + '/companies/' + companyId + '/invitations'
  const history = useQuery({ queryKey: ['vendor-company-invitations', subscriber, companyId],
    queryFn: () => api<{ invitations: Invitation[] }>(path), enabled: showHistory && !!companyId, retry: false })
  async function invite(data: FormData) {
    setBusy(true); setError(''); setSent(false)
    try {
      await api(path, 'POST', { email: data.get('email') })
      if (showHistory) await history.refetch()
      setSent(true)
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }
  return <Card className="workspace-card"><h2>Invite the client administrator</h2>
    <p>The invitation gives the recipient administrator access to the selected company for setup.</p>
    <form className="workspace-form" onSubmit={event => { event.preventDefault(); void invite(new FormData(event.currentTarget)) }}>
      <Field id="invite-company" label="Company for invitation"><Select id="invite-company" name="company"
        value={companyId} onChange={event => { selectCompany(event.target.value); setError(''); setSent(false) }} disabled={busy} required>
        <option value="">Select a company</option>
        {companies.map(company => <option value={company.id} key={company.id}>{company.code} · {company.registeredName}</option>)}
      </Select></Field>
      <Field id="invite-administrator" label="Client administrator email"><Input id="invite-administrator" name="email" type="email" maxLength={254} required /></Field>
      <Button type="submit" disabled={busy || !companyId}>Send setup invitation</Button>
    </form>
    {sent && <p role="status">Setup invitation created.</p>}
    {error && <ErrorState>{error}</ErrorState>}
    {showHistory && companyId && <><h3>Company administrator invitations</h3>
      {history.isPending ? <LoadingState /> : history.isError ? <ErrorState>{errorMessage(history.error)}</ErrorState> :
        history.data.invitations.length ? <Table className="workspace-table vendor-invitation-table" aria-label="Company administrator invitations">
          <thead><tr><th scope="col">Email</th><th scope="col">Status</th><th scope="col">Expires · Manila</th></tr></thead>
          <tbody>{history.data.invitations.map(item => <tr key={item.id}><td>{item.email}</td>
            <td><Badge tone={item.status === 'Accepted' ? 'success' : item.status === 'Pending' ? 'warning' : 'neutral'}>{item.status}</Badge></td>
            <td>{manilaTimestamp.format(new Date(item.expiresAt))}</td></tr>)}</tbody>
        </Table> : <p>No vendor invitations for this company.</p>}
    </>}
  </Card>
}
