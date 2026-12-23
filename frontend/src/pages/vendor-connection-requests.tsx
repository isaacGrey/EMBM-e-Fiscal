import { useState, type FormEvent } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { Badge, Button, Card, ErrorState, Field, Input, LoadingState, Select } from '@/components/ui'
import { api, errorMessage, manilaTimestamp, type SubmittedCompanyProfile } from '@/lib/account-api'

type Request = {
  id: string; companyName: string; contactName: string; email: string; phone: string
  connection: string; notes: string | null; createdAt: string; contactedAt: string | null
  notifiedAt: string | null; emailConfirmedAt: string | null; subscriberId: string | null; company: { id: string; registeredName: string } | null; hasProfile: boolean
  archivedAt: string | null
}
type Inbox = { total: number; pageSize: number; mailbox: string | null; notificationReady: boolean; items: Request[] }

const base = '/vendor/onboarding/requests'

export function VendorConnectionRequests({ canManageEmail }: { canManageEmail: boolean }) {
  const [status, setStatus] = useState('')
  const [deleted, setDeleted] = useState(false)
  const [adding, setAdding] = useState(false)
  const [page, setPage] = useState(1)
  const inbox = useQuery({
    queryKey: ['connection-requests', status, page, deleted],
    queryFn: () => api<Inbox>(base + '?' + new URLSearchParams({ status: deleted ? '' : status, page: String(page), deleted: String(deleted) })),
    retry: false,
  })
  return <>
    <Card className="workspace-card">
      <h2>Client inquiries</h2>
      <div className="access-actions" role="group" aria-label="Connection request view">
        <Button variant={deleted ? 'light' : 'secondary'} aria-pressed={!deleted} onClick={() => { setDeleted(false); setPage(1) }}>Requests</Button>
        <Button variant={deleted ? 'secondary' : 'light'} aria-pressed={deleted} onClick={() => { setDeleted(true); setPage(1); setAdding(false) }}>Deleted</Button>
        {!deleted && !adding && <Button onClick={() => setAdding(true)}>Add request</Button>}
      </div>
      <p>Reply to the contact, record the follow-up, then approve company setup.</p>
      {inbox.data?.mailbox && <p>Official email <strong>{inbox.data.mailbox}</strong></p>}
      {inbox.data && !inbox.data.notificationReady && <p>Email notification delivery is pending. Requests are available here.</p>}
      {canManageEmail && <Link className="text-link" to="/portal/admin/official-email">Manage official email</Link>}
      {!deleted && <Field id="request-filter" label="Request status">
        <Select id="request-filter" value={status} onChange={event => { setStatus(event.target.value); setPage(1) }}>
          <option value="">All requests</option><option value="new">New</option>
          <option value="contacted">Contacted</option><option value="approved">Approved</option>
        </Select>
      </Field>}
    </Card>
    {adding && <Card className="workspace-card"><h2>Add connection request</h2>
      <RequestEditor close={() => setAdding(false)} saved={async () => {
        setAdding(false)
        if (status || page > 1) { setStatus(''); setPage(1) }
        else await inbox.refetch()
      }} />
    </Card>}
    {inbox.isPending ? <LoadingState /> : inbox.isError ? <ErrorState>{errorMessage(inbox.error)}</ErrorState> : <>
      {inbox.data.items.length === 0 && <Card className="workspace-card"><p>No matching connection requests.</p></Card>}
      {inbox.data.items.map(item => <RequestCard key={item.id} item={item} refresh={async (moved) => {
        if (moved && page > 1 && inbox.data.items.length === 1) setPage(page - 1)
        else await inbox.refetch()
      }} />)}
      {(page > 1 || page * inbox.data.pageSize < inbox.data.total) && <div className="access-actions">
        <Button type="button" variant="light" disabled={page === 1} onClick={() => setPage(page - 1)}>Previous</Button>
        <span>Page {page}</span>
        <Button type="button" variant="light" disabled={page * inbox.data.pageSize >= inbox.data.total} onClick={() => setPage(page + 1)}>Next</Button>
      </div>}
    </>}
  </>
}

function RequestEditor({ item, saved, close }: { item?: Request; saved: () => Promise<unknown>; close: () => void }) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const fields = [
    ['companyName', 'Company name', 150, 'text'], ['contactName', 'Contact name', 100, 'text'],
    ['email', 'Contact email', 254, 'email'], ['phone', 'Contact number', 30, 'tel'],
  ] as const
  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setBusy(true); setError('')
    const data = Object.fromEntries(new FormData(event.currentTarget))
    try {
      await api(item ? base + '/' + item.id : base + '/manual', item ? 'PUT' : 'POST', data)
      await saved()
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }
  const prefix = 'request-edit-' + (item?.id ?? 'new')
  return <form className="workspace-form" onSubmit={event => void submit(event)}>
    <div className="form-grid">
      {fields.map(([key, label, max, type]) => <Field key={key} id={prefix + key} label={label}>
        <Input id={prefix + key} name={key} type={type} maxLength={max} defaultValue={item?.[key]}
          required readOnly={key === 'email' && !!item?.subscriberId} />
      </Field>)}
      <Field id={prefix + 'connection'} label="Connection type">
        <Select id={prefix + 'connection'} name="connection" defaultValue={item?.connection ?? 'Standalone eFiscal'} required>
          {['Standalone eFiscal', 'AccountingSuite / 1C', 'Other accounting software'].map(choice => <option key={choice}>{choice}</option>)}
        </Select>
      </Field>
      <Field id={prefix + 'notes'} label="Setup notes"><textarea className="control" id={prefix + 'notes'}
        name="notes" rows={2} maxLength={1000} defaultValue={item?.notes ?? ''} /></Field>
    </div>
    {error && <ErrorState>{error}</ErrorState>}
    <div className="access-actions">
      <Button type="submit" disabled={busy}>{item ? 'Save changes' : 'Add request'}</Button>
      <Button type="button" variant="light" disabled={busy} onClick={close}>Cancel</Button>
    </div>
  </form>
}

function RequestCard({ item, refresh }: { item: Request; refresh: (moved?: boolean) => Promise<unknown> }) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [showProfile, setShowProfile] = useState(false)
  const [editing, setEditing] = useState(false)
  const profile = useQuery({ queryKey: ['connection-request-profile', item.id],
    queryFn: () => api<SubmittedCompanyProfile>(base + '/' + item.id + '/profile'), enabled: showProfile, retry: false })
  const subject = encodeURIComponent('Your EMBM eFiscal connection request ' + item.id)
  const email = encodeURIComponent(item.email).replace('%40', '@')

  async function update(action: 'contacted' | 'prepare', userLimit?: number) {
    setBusy(true); setError('')
    try {
      await api(base + '/' + item.id + '/' + action, action === 'prepare' ? 'POST' : 'PUT', userLimit === undefined ? undefined : { userLimit })
      await refresh()
    } catch (failure) {
      setError(errorMessage(failure))
    } finally {
      setBusy(false)
    }
  }
  async function changeArchive() {
    if (!item.archivedAt && !window.confirm('Move this connection request to Deleted?')) return
    setBusy(true); setError('')
    try {
      const path = base + '/' + item.id
      await api(item.archivedAt ? path + '/restore' : path, item.archivedAt ? 'POST' : 'DELETE')
      await refresh(true)
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }

  return <Card className="workspace-card">
    <div className="access-actions">
      <h2>{item.companyName}</h2>
      <Badge tone={item.company ? 'success' : undefined}>
        {item.archivedAt ? 'Deleted' : item.company ? 'Company created' : item.subscriberId ? 'Approved' : item.contactedAt ? 'Contacted' : 'New'}
      </Badge>
    </div>
    <dl className="workspace-definitions">
      <div><dt>Contact</dt><dd>{item.contactName} · {item.email}</dd></div>
      <div><dt>Contact number</dt><dd>{item.phone}</dd></div>
      <div><dt>Connection</dt><dd>{item.connection}</dd></div>
      <div><dt>Received · Manila</dt><dd>{manilaTimestamp.format(new Date(item.createdAt))}</dd></div>
      {item.notifiedAt && <div><dt>Mailbox notification</dt><dd>{manilaTimestamp.format(new Date(item.notifiedAt))}</dd></div>}
      {item.subscriberId && <div><dt>Contact email confirmation</dt><dd>{item.emailConfirmedAt ? 'Confirmed' : 'Pending'}</dd></div>}
      {item.notes && <div><dt>Setup notes</dt><dd className="request-notes">{item.notes}</dd></div>}
    </dl>
    {item.hasProfile && <details onToggle={event => setShowProfile(event.currentTarget.open)}>
      <summary>Submitted company profile</summary>
      {showProfile && (profile.isPending ? <LoadingState /> : profile.isError ? <ErrorState>{errorMessage(profile.error)}</ErrorState> :
        <><dl className="workspace-definitions">{[
          ['Registered address', profile.data.address], ['TIN', profile.data.tin], ['Registered RDO', profile.data.rdoCode],
          ['VAT registration', profile.data.vatStatus], ['BIR registration details', profile.data.registrationDetails],
          ['Business classification', profile.data.businessClassification], ['Trade name', profile.data.tradeName],
        ].filter(([, value]) => value).map(([label, value]) => <div key={label}><dt>{label}</dt><dd>{value}</dd></div>)}</dl>
          {profile.data.logo && <div className="onboarding-logo">
            <img src={profile.data.logo} alt="Submitted company logo" width={48} height={48} style={{ objectFit: 'contain' }} />
          </div>}
        </>)}
    </details>}
    {error && <ErrorState>{error}</ErrorState>}
    {editing && <RequestEditor item={item} close={() => setEditing(false)}
      saved={async () => { setEditing(false); await refresh() }} />}
    <div className="access-actions">
      <Button type="button" variant="light" disabled={busy || editing} onClick={() => void changeArchive()}>{item.archivedAt ? 'Restore' : 'Delete'}</Button>
      {!item.archivedAt && !editing && <Button type="button" variant="light" disabled={busy} onClick={() => setEditing(true)}>Edit request</Button>}
      {!item.archivedAt && <>
      <Button variant="light" asChild><a href={'mailto:' + email + '?subject=' + subject}>Reply by email</a></Button>
      {!item.contactedAt && <Button type="button" disabled={busy} onClick={() => void update('contacted')}>Mark contacted</Button>}
      {item.subscriberId && <Button asChild><Link to={'/portal/admin/companies?request=' + item.id}>
        {item.company ? 'Open company setup' : 'Create company file'}
      </Link></Button>}
      </>}
    </div>
    {!item.archivedAt && item.contactedAt && !item.subscriberId && <form className="workspace-form" onSubmit={event => {
      event.preventDefault()
      void update('prepare', Number(new FormData(event.currentTarget).get('userLimit')))
    }}>
      <Field id={'users-' + item.id} label="Client user limit">
        <Input id={'users-' + item.id} name="userLimit" type="number" min={1} max={50} defaultValue={3} required />
      </Field>
      <div><Button type="submit" disabled={busy}>Approve company setup</Button></div>
    </form>}
  </Card>
}
