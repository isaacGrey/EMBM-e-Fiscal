import { useState, type FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Badge, Button, Card, Dialog, DialogContent, ErrorState, Field, Input, LoadingState, Select, Table } from '@/components/ui'
import { api, errorMessage, manilaTimestamp } from '@/lib/account-api'
import './documents.css'
import './workspace.css'

type AccessUser = { id: string; fullName: string; email: string; kind: string; status: string }
type Directory = { items: AccessUser[]; page: number; hasMore: boolean }
type UserAccess = {
  user: AccessUser
  canManage: boolean
  sessions: { id: string; createdAt: string; expiresAt: string }[]
  memberships: Membership[]
  companyChoices: { id: string; subscriberId: string; code: string; registeredName: string }[]
  roles: { id: string; name: string; grants: string[] }[]
  companies: { subscriberId: string; companyId: string }[]
  permissions: string[]
  audit: { actorId: string; action: string; at: string }[]
}
type Membership = { subscriberId: string; name: string; roleId: string; editable: boolean }
type FinancialRule = { id: string; label: string; authority: string; source: string; supportedFrom: string
  version: string; verificationStatus: string; restrictions: string }
type Change = { label: string; endpoint: string; method?: 'PUT'; data?: { status: string } | { roleId: string; companyIds: string[] } }
const base = '/vendor/access/users'
const key = ['vendor-access']

export function VendorAccess() {
  const client = useQueryClient()
  const [search, setSearch] = useState('')
  const [filter, setFilter] = useState('')
  const [page, setPage] = useState(1)
  const [viewRules, setViewRules] = useState(false)
  const [selected, setSelected] = useState('')
  const [action, setAction] = useState<Change>()
  const [busy, setBusy] = useState(false)
  const [failure, setFailure] = useState('')
  const [notice, setNotice] = useState('')
  const directory = useQuery({ queryKey: [...key, filter, page], retry: false,
    queryFn: () => api<Directory>(base + '?' + new URLSearchParams({ q: filter, page: String(page) })) })
  const detail = useQuery({ queryKey: [...key, 'user', selected], enabled: !!selected, retry: false,
    queryFn: () => api<UserAccess>(base + '/' + selected) })
  const rules = useQuery({ queryKey: [...key, 'financial-rules'], enabled: viewRules, retry: false,
    queryFn: () => api<FinancialRule[]>('/vendor/access/financial-rules') })
  const account = detail.data
  const path = base + '/' + selected

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setFilter(search.trim())
    setPage(1)
  }
  async function confirm() {
    if (!action || busy) return
    setBusy(true)
    setFailure('')
    setNotice('')
    try {
      await api(action.endpoint, action.method ?? 'POST', action.data)
      await client.invalidateQueries({ queryKey: key })
      setAction(undefined)
      setNotice('Access change saved.')
    } catch (error) {
      setFailure(errorMessage(error))
    } finally {
      setBusy(false)
    }
  }

  return <div className="doc-stack vendor-access">
    <Card className="workspace-card doc-panel">
      <div className="doc-toolbar"><h2>Access management</h2><Badge tone="warning">Development accounts</Badge></div>
      <form className="doc-actions" onSubmit={submit}>
        <Field id="access-email" label="Search by email"><Input id="access-email" type="search" maxLength={120} value={search}
          onChange={event => setSearch(event.currentTarget.value)} /></Field>
        <Button type="submit">Search</Button>
      </form>
      {directory.isPending ? <LoadingState /> : directory.isError ? <ErrorState>{errorMessage(directory.error)}</ErrorState>
        : directory.data.items.length ? <div className="doc-table" role="region" aria-label="Development accounts" tabIndex={0}>
          <Table><thead><tr>{['Account', 'Identity', 'Status', 'Access'].map(title => <th scope="col" key={title}>{title}</th>)}</tr></thead>
            <tbody>{directory.data.items.map(user => <tr key={user.id}><td>{user.email}</td><td>{user.kind}</td><td>{user.status}</td>
              <td><Button type="button" variant="light" aria-label={'View access for ' + user.email} aria-pressed={selected === user.id}
                onClick={() => { setSelected(user.id); setNotice('') }}>View access</Button></td></tr>)}</tbody>
          </Table>
        </div> : <p>No accounts match the search.</p>}
      {directory.data && (page > 1 || directory.data.hasMore) && <div className="doc-actions">
        <Button type="button" variant="light" disabled={page === 1} onClick={() => setPage(page - 1)}>Previous</Button>
        <span>Page {page}</span>
        <Button type="button" variant="light" disabled={!directory.data.hasMore} onClick={() => setPage(page + 1)}>Next</Button>
      </div>}
    </Card>
    {selected && (detail.isPending ? <LoadingState label="Loading account access…" /> : detail.isError ? <ErrorState>{errorMessage(detail.error)}</ErrorState> : account &&
      <Card className="workspace-card doc-panel">
        <div className="doc-toolbar"><div><h3>{account.user.fullName}</h3><p>{account.user.email}</p></div><Badge>{account.user.status}</Badge></div>
        {notice && <p role="status">{notice}</p>}
        {account.canManage && ['Verified', 'Suspended'].includes(account.user.status) && <Button type="button" variant="light" onClick={() => {
          const suspend = account.user.status === 'Verified'
          setAction({ endpoint: path + '/status', label: suspend ? 'Suspend account' : 'Restore access',
            data: { status: suspend ? 'Suspended' : 'Verified' } })
        }}>{account.user.status === 'Verified' ? 'Suspend account' : 'Restore access'}</Button>}
        <h4>Active sessions</h4>
        {account.sessions.length ? <dl className="workspace-definitions">{account.sessions.map(session =>
          <div key={session.id}><dt>Started {manilaTimestamp.format(new Date(session.createdAt))}</dt>
            <dd className="doc-actions">Expires {manilaTimestamp.format(new Date(session.expiresAt))}
              {account.canManage && <Button type="button" variant="light" onClick={() => setAction({
                endpoint: path + '/sessions/' + session.id + '/revoke', label: 'Revoke session',
              })}>Revoke session</Button>}</dd></div>)}</dl> : <p>No active sessions.</p>}
        <details><summary>Memberships and grants</summary>
          {!account.memberships.length && !account.companies.length && !account.permissions.length && <p>No direct assignments.</p>}
          <dl className="workspace-definitions">
            {account.memberships.map(membership => <div key={membership.subscriberId}><dt>{membership.name}</dt><dd>{membership.roleId}</dd></div>)}
            {account.permissions.map(permission => <div key={permission}><dt>Vendor permission</dt><dd>{permission}</dd></div>)}
          </dl>
          {account.canManage && account.memberships.filter(membership => membership.editable).map(membership =>
            <MembershipEditor key={membership.subscriberId + ':' + membership.roleId + ':' + account.companies.map(x => x.companyId).join(',')}
              account={account} membership={membership} stage={(roleId, companyIds) => setAction({
                label: 'Update role and company access', endpoint: path + '/memberships/' + membership.subscriberId,
                method: 'PUT', data: { roleId, companyIds },
              })} />)}
        </details>
        <details><summary>Access change history</summary>
          {account.audit.length ? <dl className="workspace-definitions">{account.audit.map((event, index) =>
            <div key={index}><dt>{manilaTimestamp.format(new Date(event.at))}</dt><dd>{event.action.split('.').at(-1)} · {event.actorId}</dd></div>)}</dl>
            : <p>No access changes recorded.</p>}
        </details>
      </Card>)}
    <Card className="workspace-card doc-panel">
      <details onToggle={event => setViewRules(event.currentTarget.open)}>
        <summary>Supported financial rules</summary>
        {rules.isPending ? <LoadingState label="Loading the platform rule catalog…" />
          : rules.isError ? <ErrorState>{errorMessage(rules.error)}</ErrorState>
          : rules.data.map(rule => <details key={rule.id} className="access-rule">
            <summary>{rule.label} · {rule.version}</summary>
            <p>{rule.verificationStatus === 'VerifiedScope' ? 'Supported within the listed scope' : 'Reference only'}</p>
            <p>{rule.restrictions}</p>
            <p>Catalog coverage begins {rule.supportedFrom}. <a className="text-link" href={rule.source} target="_blank" rel="noreferrer">{rule.authority} source</a></p>
          </details>)}
      </details>
    </Card>
    <Dialog open={!!action} onOpenChange={open => { if (!open && !busy) { setAction(undefined); setFailure('') } }}>
      {action && <DialogContent title={action.label} description={account?.user.email ?? 'Confirm the access change.'}>
        {failure && <ErrorState>{failure}</ErrorState>}
        <div className="doc-actions">
          <Button type="button" variant="light" disabled={busy} onClick={() => { setAction(undefined); setFailure('') }}>Cancel</Button>
          <Button type="button" disabled={busy} onClick={() => void confirm()}>{busy ? 'Saving…' : 'Confirm change'}</Button>
        </div>
      </DialogContent>}
    </Dialog>
  </div>
}

function MembershipEditor({ account, membership, stage }: {
  account: UserAccess; membership: Membership; stage: (roleId: string, companyIds: string[]) => void
}) {
  const [role, setRole] = useState(membership.roleId)
  const [companies, setCompanies] = useState(account.companies.filter(x => x.subscriberId === membership.subscriberId).map(x => x.companyId))
  const key = 'membership-role-' + membership.subscriberId
  const choices = account.companyChoices.filter(x => x.subscriberId === membership.subscriberId)
  return <fieldset className="access-rule company-checks">
    <legend>{membership.name}</legend>
    <Field id={key} label="Client team role"><Select id={key} value={role} onChange={event => setRole(event.target.value)}>
      {account.roles.map(option => <option key={option.id} value={option.id}>{option.name}</option>)}
    </Select></Field>
    {choices.map(company => <label className="doc-check" key={company.id}>
      <input type="checkbox" checked={companies.includes(company.id)} onChange={event => setCompanies(current =>
        event.target.checked ? [...current, company.id] : current.filter(id => id !== company.id))} />
      {company.code} · {company.registeredName}
    </label>)}
    <details><summary>Permissions for selected role</summary>
      <ul className="grants-grid">{account.roles.find(option => option.id === role)?.grants.map(grant => <li key={grant}>{grant}</li>)}</ul>
    </details>
    <Button type="button" variant="light" disabled={!companies.length} onClick={() => stage(role, companies)}>Review assignment</Button>
  </fieldset>
}
