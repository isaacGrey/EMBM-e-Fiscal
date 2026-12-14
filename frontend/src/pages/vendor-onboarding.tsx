import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useSearchParams } from 'react-router-dom'
import { Badge, Button, Card, ErrorState, Field, Input, LoadingState, Select, Table } from '@/components/ui'
import { CompanyWizard, type CreatedCompany } from '@/components/company-forms'
import { api, errorMessage, manilaTimestamp, type RdoReference, type SubmittedCompanyProfile } from '@/lib/account-api'

type OnboardingLookup = {
  subscribers: { id: string; name: string; companyLimit: number; companies: CreatedCompany[] }[]
  rdos: RdoReference[]
}

export function VendorOnboarding({ invitationsOnly = false, canReview = false, canAssignBir = false, canManageCredits = false }: {
  invitationsOnly?: boolean; canReview?: boolean; canAssignBir?: boolean; canManageCredits?: boolean
}) {
  const cache = useQueryClient()
  const [params] = useSearchParams()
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
  const focusedSubscriber = params.get('subscriber')
  const focusedCompany = params.get('company')
  const request = params.get('request')
  if (!invitationsOnly && request) return <ManualCompanySetup key={request} request={request} canManageCredits={canManageCredits} />
  if (invitationsOnly && focusedSubscriber && focusedCompany)
    return <FocusedClientAccess key={focusedSubscriber + focusedCompany} subscriber={focusedSubscriber} companyId={focusedCompany} />
  return <>
    <Card className="workspace-card">
      <h2>{invitationsOnly ? 'Find the client company' : 'Client company setup'}</h2>
      {!invitationsOnly && <p>For a new client, start in <Link className="text-link" to="/portal/vendor/connection-requests">Connection Requests</Link>. To add a company for an existing client, find their verified Account Owner.</p>}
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
      {newCompany && <div className="access-actions"><p role="status">Company file created. {newCompany.registeredName}</p>
        {newCompany.databaseProvisioned && <Badge tone="success">Registration evidence database ready</Badge>}
        <Link className="text-link" to={'/portal/vendor/client-users?' + new URLSearchParams({ subscriber, company: newCompany.id })}>Manage client user access</Link>
        {canAssignBir && <Link className="text-link" to={'/portal/vendor/bir-access?' + new URLSearchParams({ subscriber, company: newCompany.id })}>Assign BIR access</Link>}
      </div>}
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
    {selected && selected.companies.length > 0 && (invitationsOnly || newCompany) && <InviteAdministrator key={'invite-' + subscriber}
      subscriber={subscriber} companies={selected.companies} companyId={companyId}
      selectCompany={setInvitationCompany} showHistory={invitationsOnly} initialRole={newCompany ? 'company-admin' : 'client-operator'} />}
    {!invitationsOnly && lookup && selected && selected.companies.length < selected.companyLimit && (newCompany
      ? <Button type="button" variant="light" onClick={() => setCreated(undefined)}>Set up another company</Button>
      : <CompanyWizard key={'company-' + subscriber} path={'/vendor/onboarding/' + subscriber} rdos={lookup.rdos} complete={companyCreated} />)}
  </>
}

function ManualCompanySetup({ request, canManageCredits }: { request: string; canManageCredits: boolean }) {
  const cache = useQueryClient()
  const [confirming, setConfirming] = useState(false)
  const [confirmationError, setConfirmationError] = useState('')
  const [confirmationNotice, setConfirmationNotice] = useState('')
  const requestPath = '/vendor/onboarding/requests/' + encodeURIComponent(request)
  const setup = useQuery({
    queryKey: ['manual-company-setup', request],
    queryFn: () => api<{ id: string; name: string; email: string; phone: string; profile: SubmittedCompanyProfile | null
      ownerAssigned: boolean; emailConfirmedAt: string | null; companies: CreatedCompany[]; rdos: RdoReference[] }>(requestPath + '/setup'),
    retry: false,
    refetchInterval: query => query.state.data?.emailConfirmedAt ? false : 8000,
  })
  async function resendConfirmation() {
    setConfirming(true); setConfirmationError(''); setConfirmationNotice('')
    try {
      await api(requestPath + '/resend-confirmation', 'POST')
      setConfirmationNotice('Confirmation email requested.')
    } catch (failure) { setConfirmationError(errorMessage(failure)) }
    finally { setConfirming(false) }
  }
  if (setup.isPending) return <LoadingState />
  if (setup.isError) return <ErrorState>{errorMessage(setup.error)}</ErrorState>
  const { id, name, email, phone, profile, companies, rdos, ownerAssigned, emailConfirmedAt } = setup.data
  const company = companies[0]
  return <>
    <Card className="workspace-card">
      <Link className="text-link" to="/portal/vendor/connection-requests">Back to connection requests</Link>
      <h2>{name}</h2>
      <div className="access-actions">
        <Badge tone={emailConfirmedAt ? 'success' : 'warning'}>{emailConfirmedAt ? 'Onboarding email confirmed' : 'Email confirmation pending'}</Badge>
        {!emailConfirmedAt && !ownerAssigned && <Button type="button" variant="light" disabled={confirming} onClick={() => void resendConfirmation()}>
          Send a new confirmation code
        </Button>}
      </div>
      {confirmationNotice && <p role="status">{confirmationNotice}</p>}
      {confirmationError && <ErrorState>{confirmationError}</ErrorState>}
      {company ? <>
        <p role="status">Company file created. {company.registeredName}</p>
        {company.databaseProvisioned && <Badge tone="success">Registration evidence database ready</Badge>}
        <div className="access-actions">
          <Link className="text-link" to={'/portal/vendor/client-users?' + new URLSearchParams({ subscriber: id, company: company.id })}>Manage client users</Link>
          <Link className="text-link" to={'/portal/vendor/companies?' + new URLSearchParams({ subscriber: id, invoicePermit: company.id })}>Invoice permit</Link>
          <Link className="text-link" to={'/portal/vendor/companies?' + new URLSearchParams({ subscriber: id, numbering: company.id })}>Document numbering</Link>
          {canManageCredits && <Link className="text-link" to={'/portal/vendor/credits?' + new URLSearchParams({ subscriber: id })}>Allocate client credits</Link>}
        </div>
      </> : <p>Confirm the business details before creating the company file.</p>}
    </Card>
    {company ? (ownerAssigned || emailConfirmedAt ? <InviteAdministrator subscriber={id} companies={companies} companyId={company.id} selectCompany={() => {}}
      showHistory fixedCompany initialRole="company-admin" ownerEmail={ownerAssigned ? undefined : email} /> :
        <Card className="workspace-card"><p>The approved contact must confirm their email before you can send the company activation invitation.</p></Card>)
      : <CompanyWizard path={'/vendor/onboarding/' + id} rdos={rdos} suggestedCompany={{
        registeredName: name, email, phone, address: profile?.address ?? '', businessClassification: profile?.businessClassification ?? '',
        tradeName: profile?.tradeName ?? '',
      }} suggestedLogo={profile?.logo} suggestedTaxpayer={profile ? { tin: profile.tin, vatStatus: profile.vatStatus, rdoCode: profile.rdoCode,
        registrationDetails: profile.registrationDetails } : undefined}
        complete={() => {
          void setup.refetch()
          void cache.invalidateQueries({ queryKey: ['connection-requests'] })
          void cache.invalidateQueries({ queryKey: ['vendor-monitoring'] })
        }} />}
  </>
}

type Invitation = { id: string; email: string; expiresAt: string; roleId: string; status: 'Accepted' | 'Pending' | 'Expired' }
type CompanyUser = {
  id: string; fullName: string; email: string; roleId: string; identityStatus: string
  assigned: boolean; suspended: boolean; roleEditable: boolean
}
type CompanyUsers = { company: CreatedCompany; members: CompanyUser[]; hasMore: boolean }
const clientRole = 'client-operator'
const adminRole = 'company-admin'
const roleName = (id: string) => id === 'owner' ? 'Account Owner' : id === adminRole ? 'Company Administrator' : id === clientRole ? 'Client Operator' : id

function FocusedClientAccess({ subscriber, companyId }: { subscriber: string; companyId: string }) {
  const path = '/vendor/onboarding/' + encodeURIComponent(subscriber) + '/companies/' + encodeURIComponent(companyId) + '/users'
  const cache = useQueryClient()
  const [filter, setFilter] = useState('')
  const [page, setPage] = useState(1)
  const [editing, setEditing] = useState<CompanyUser>()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const users = useQuery({ queryKey: ['vendor-company-users', path, filter, page], retry: false,
    queryFn: () => api<CompanyUsers>(path + '?' + new URLSearchParams({ q: filter, page: String(page) })) })
  async function update(member: CompanyUser, action: 'PUT' | 'DELETE') {
    setBusy(true); setError(''); setNotice('')
    try {
      await api(path + '/' + member.id, action, action === 'PUT' ? { roleId: member.roleId, suspended: member.suspended } : undefined)
      setEditing(undefined)
      if (action === 'DELETE' && users.data?.members.length === 1 && page > 1) setPage(page - 1)
      await cache.invalidateQueries({ queryKey: ['vendor-company-users', path] })
      setNotice(action === 'DELETE' ? 'User removed from this company.' : 'Company user access saved.')
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }
  if (users.isError) return <ErrorState>{errorMessage(users.error)}</ErrorState>
  const company = users.data?.company
  return <>
    <Card className="workspace-card"><Link className="text-link" to="/portal/vendor/companies">Back to Companies</Link>
      <h2>{company?.registeredName ?? 'Company users'}</h2>
      <p>Review access for this company. Search by name or email to find an existing user on the client account.</p>
      <form className="connect-actions" onSubmit={event => {
        event.preventDefault(); setPage(1); setEditing(undefined); setFilter(String(new FormData(event.currentTarget).get('q')).trim())
      }}><Field id="operator-search" label="Search client users"><Input id="operator-search" name="q" type="search" maxLength={100} /></Field>
        <Button type="submit" variant="light">Search</Button></form>
      {users.isPending ? <LoadingState /> : users.data.members.length ?
        <Table className="workspace-table vendor-invitation-table" aria-label="Company users">
          <thead><tr><th scope="col">User</th><th scope="col">Role</th><th scope="col">Company access</th><th scope="col">Actions</th></tr></thead>
          <tbody>{users.data.members.map(member => <tr key={member.id}>
            <td>{member.fullName}<br />{member.email}</td><td>{roleName(member.roleId)}</td>
            <td><Badge tone={member.assigned && !member.suspended ? 'success' : 'neutral'}>
              {member.suspended ? 'Suspended' : member.assigned ? member.identityStatus === 'Verified' ? 'Active' : member.identityStatus : 'Unassigned'}
            </Badge></td>
            <td>{member.roleId !== 'owner' && <div className="access-actions">
              {([clientRole, adminRole].includes(member.roleId)) &&
                <Button type="button" variant="light" disabled={busy}
                  onClick={() => setEditing(member)}>{member.assigned ? 'Edit access' : 'Add to company'}</Button>}
              {member.assigned && <Button type="button" variant="light" disabled={busy} onClick={() => {
                if (window.confirm('Remove ' + member.fullName + ' from ' + company?.registeredName + '?')) void update(member, 'DELETE')
              }}>Remove access</Button>}
            </div>}</td>
          </tr>)}</tbody>
        </Table> : <p>No matching company users.</p>}
      {(page > 1 || users.data?.hasMore) && <div className="access-actions">
        <Button variant="light" disabled={page === 1 || busy} onClick={() => { setEditing(undefined); setPage(page - 1) }}>Previous</Button>
        <span>Page {page}</span>
        <Button variant="light" disabled={!users.data?.hasMore || busy} onClick={() => { setEditing(undefined); setPage(page + 1) }}>Next</Button>
      </div>}
      {editing && <form className="workspace-form" onSubmit={event => { event.preventDefault(); void update(editing, 'PUT') }}>
        <h3>{editing.assigned ? 'Edit access for ' : 'Add access for '}{editing.fullName}</h3>
        <Field id="edit-company-role" label="Company role"><Select id="edit-company-role" value={editing.roleId}
          disabled={busy || !editing.roleEditable} onChange={event => setEditing({ ...editing, roleId: event.target.value })}>
          <option value={clientRole}>Client Operator</option><option value={adminRole}>Company Administrator</option>
        </Select></Field>
        {!editing.roleEditable && <p>The current role also applies to the user's other company files.</p>}
        {editing.assigned && <Field id="edit-company-status" label="Company access"><Select id="edit-company-status"
          value={editing.suspended ? 'suspended' : 'active'} disabled={busy}
          onChange={event => setEditing({ ...editing, suspended: event.target.value === 'suspended' })}>
          <option value="active">Active</option><option value="suspended">Suspended</option>
        </Select></Field>}
        <div className="access-actions"><Button type="submit" disabled={busy}>Save access</Button>
          <Button type="button" variant="light" disabled={busy} onClick={() => setEditing(undefined)}>Cancel</Button></div>
      </form>}
      {notice && <p role="status">{notice}</p>}
      {error && <ErrorState>{error}</ErrorState>}
    </Card>
    {company && <InviteAdministrator subscriber={subscriber} companies={[company]} companyId={companyId}
      selectCompany={() => {}} showHistory fixedCompany />}
  </>
}

function InviteAdministrator({ subscriber, companies, companyId, selectCompany, showHistory, fixedCompany = false, initialRole = 'client-operator', ownerEmail }: {
  subscriber: string; companies: CreatedCompany[]; companyId: string; selectCompany: (id: string) => void
  showHistory: boolean; fixedCompany?: boolean; initialRole?: 'client-operator' | 'company-admin'; ownerEmail?: string
}) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [sent, setSent] = useState(false)
  const [cancelled, setCancelled] = useState(false)
  const path = '/vendor/onboarding/' + subscriber + '/companies/' + companyId + '/invitations'
  const history = useQuery({ queryKey: ['vendor-company-invitations', subscriber, companyId],
    queryFn: () => api<{ invitations: Invitation[] }>(path), enabled: showHistory && !!companyId, retry: false })
  async function invite(data: FormData) {
    setBusy(true); setError(''); setSent(false); setCancelled(false)
    try {
      await api(path, 'POST', { email: ownerEmail ?? data.get('email'), roleId: ownerEmail ? 'owner' : data.get('role'), reissue: activeOwnerInvite })
      if (showHistory) await history.refetch()
      setSent(true)
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }
  async function cancelInvitation(invitation: Invitation) {
    setBusy(true); setError(''); setSent(false); setCancelled(false)
    try {
      await api(path + '/' + invitation.id, 'DELETE')
      await history.refetch()
      setCancelled(true)
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }
  const activeOwnerInvite = !!ownerEmail && (history.data?.invitations.some(item => item.roleId === 'owner' && item.status === 'Pending') ?? false)
  return <Card className="workspace-card"><h2>{ownerEmail ? 'Invite the account owner' : 'Invite a client user'}</h2>
    <p>{ownerEmail ? 'The confirmed contact receives a private link and company activation code.' : 'The invitation is limited to the selected company file.'}</p>
    {showHistory && !fixedCompany && companyId && <Link className="text-link"
      to={'/portal/vendor/client-users?' + new URLSearchParams({ subscriber, company: companyId })}>Open company user list</Link>}
    <form className="workspace-form" onSubmit={event => { event.preventDefault(); void invite(new FormData(event.currentTarget)) }}>
      {!fixedCompany && <Field id="invite-company" label="Company for invitation"><Select id="invite-company" name="company"
        value={companyId} onChange={event => { selectCompany(event.target.value); setError(''); setSent(false) }} disabled={busy} required>
        <option value="">Select a company</option>
        {companies.map(company => <option value={company.id} key={company.id}>{company.code} · {company.registeredName}</option>)}
      </Select></Field>}
      <Field id="invite-administrator" label={ownerEmail ? 'Account owner email' : 'Client user email'}><Input id="invite-administrator" name="email"
        type="email" maxLength={254} defaultValue={ownerEmail} readOnly={!!ownerEmail} required /></Field>
      {!ownerEmail && <Field id="invite-company-role" label="Company role"><Select id="invite-company-role" name="role" defaultValue={initialRole}>
        <option value="client-operator">Client Operator</option><option value="company-admin">Company Administrator</option>
      </Select></Field>}
      <Button type="submit" disabled={busy || !companyId}>{activeOwnerInvite ? 'Replace activation invitation' : 'Send setup invitation'}</Button>
    </form>
    {sent && <p role="status">Setup invitation created.</p>}
    {cancelled && <p role="status">Company invitation cancelled.</p>}
    {error && <ErrorState>{error}</ErrorState>}
    {showHistory && companyId && <><h3>Company invitations</h3>
      {history.isPending ? <LoadingState /> : history.isError ? <ErrorState>{errorMessage(history.error)}</ErrorState> :
        history.data.invitations.length ? <Table className="workspace-table vendor-invitation-table" aria-label="Company invitations">
          <thead><tr><th scope="col">Email</th><th scope="col">Status</th><th scope="col">Expires · Manila</th><th scope="col">Actions</th></tr></thead>
          <tbody>{history.data.invitations.map(item => <tr key={item.id}><td>{item.email}<br />{roleName(item.roleId)}</td>
            <td><Badge tone={item.status === 'Accepted' ? 'success' : item.status === 'Pending' ? 'warning' : 'neutral'}>{item.status}</Badge></td>
            <td>{manilaTimestamp.format(new Date(item.expiresAt))}</td><td>{item.status === 'Pending' && item.roleId !== 'owner' &&
              <Button type="button" variant="light" disabled={busy} onClick={() => {
                if (window.confirm('Cancel the invitation for ' + item.email + '?')) void cancelInvitation(item)
              }}>Cancel invitation</Button>}</td></tr>)}</tbody>
        </Table> : <p>No vendor invitations for this company.</p>}
    </>}
  </Card>
}
