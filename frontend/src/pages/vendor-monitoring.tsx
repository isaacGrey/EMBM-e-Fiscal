import { useState, type FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link, useSearchParams } from 'react-router-dom'
import { ArrowUpRight, Inbox, Plug, ShieldCheck, Users, Wallet } from 'lucide-react'
import { Badge, Button, Card, EmptyState, ErrorState, Field, Input, LoadingState, Select } from '@/components/ui'
import { api, errorMessage, manilaTimestamp } from '@/lib/account-api'
import { ScrollTable } from './connect'
import { ActivityChart, chartDate } from '@/components/activity-chart'
import './company-reports.css'

type Metric = 'subscribers' | 'companies' | 'subscriptions' | 'paymentAttempts' | 'availableCredits' | 'creditsUsed'
type Summary = Record<Metric, number> & { connectionHealth: { status: string; count: number }[] }
type VendorActivity = { date: string; accounts: number; companies: number; requests: number }
type Directory = 'subscribers' | 'companies' | 'security'
type Row = { id: string; name: string; status: string; planId?: string; subscriberId?: string; code?: string;
  subscriberName?: string; action?: string; at?: string; developmentFixture?: boolean
  actorId?: string; actorName?: string; targetId?: string; targetName?: string; companyId?: string; companyName?: string
  branchId?: string; endpoint?: string; method?: string; statusCode?: number }
type Page<T> = { items: T[]; page: number; hasMore: boolean }
const labels = { subscribers: 'Client Accounts', companies: 'Companies', security: 'Security & Audit' }
const registerTitles = { subscribers: 'Subscriber register', companies: 'Company register', security: 'Security event register' }
const metrics: [Metric, string][] = [['subscribers', 'Client accounts'], ['companies', 'Companies'],
  ['availableCredits', 'Available credits'], ['creditsUsed', 'Credits used']]
const dateTime = (value: string) => manilaTimestamp.format(new Date(value))

export function VendorOverview({ section, canOnboard, canConnect, canAssignBir }: {
  section: 'overview' | 'credits' | 'system'; canOnboard?: boolean; canConnect?: boolean; canAssignBir?: boolean
}) {
  const summary = useQuery({ queryKey: ['vendor-monitoring', 'overview'], queryFn: () => api<Summary>('/vendor/monitoring/overview'), retry: false })
  const [days, setDays] = useState('30')
  const trend = useQuery({ queryKey: ['vendor-monitoring', 'activity', days], enabled: section === 'overview',
    queryFn: () => api<VendorActivity[]>('/vendor/monitoring/activity?days=' + days), retry: false })
  if (summary.isPending) return <LoadingState />
  if (summary.isError) return <ErrorState>{errorMessage(summary.error)}</ErrorState>
  const displayed = section === 'credits' ? metrics.slice(-2) : metrics
  const operations = [
    { path: 'connection-requests', label: 'Review connection requests', icon: Inbox, allowed: canOnboard },
    { path: 'client-users', label: 'Manage client user access', icon: Users, allowed: canOnboard },
    { path: 'credits', label: 'View client credits', icon: Wallet, allowed: true },
    { path: 'connectors', label: 'Manage API integrations', icon: Plug, allowed: canConnect },
    { path: 'bir-access', label: 'Assign company BIR access', icon: ShieldCheck, allowed: canAssignBir },
  ]
  const health = <Card className="workspace-card"><h2>Integration health</h2>
    {summary.data.connectionHealth.length ? <dl className="workspace-definitions">{summary.data.connectionHealth.map(item =>
      <div key={item.status}><dt>{item.status}</dt><dd>{item.count.toLocaleString('en-PH')}</dd></div>)}
    </dl> : <p>No connections registered.</p>}
    {canConnect && <Link className="text-link" to="/portal/admin/connectors/monitor">Open connector monitoring</Link>}
  </Card>
  return <section className="workspace-stack">
    {section !== 'system' && <dl className="vendor-metrics" aria-label="Platform totals">{displayed.map(([key, label]) =>
      <div className="card vendor-metric" key={key}>
        <dt>{label}</dt><dd>{summary.data[key].toLocaleString('en-PH')}</dd>
      </div>)}</dl>}
    {section === 'overview' && <div className="vendor-dashboard-panels">
      <Card className="workspace-card"><h2>Vendor operations</h2>
        <ul className="vendor-operations-list">{operations.filter(item => item.allowed).map(({ path, label, icon: Icon }) =>
          <li key={path}><Link to={'/portal/admin/' + path}><Icon size={18} aria-hidden="true" /> {label}<ArrowUpRight size={15} aria-hidden="true" /></Link></li>)}</ul>
      </Card>
      {health}
    </div>}
    {section === 'overview' && <>
      <Card className="workspace-card"><Field id="vendor-dashboard-days" label="Onboarding period">
        <Select id="vendor-dashboard-days" value={days} onChange={event => setDays(event.target.value)}>
          <option value="7">Last 7 days</option><option value="30">Last 30 days</option><option value="90">Last 90 days</option>
        </Select>
      </Field></Card>
      {trend.isPending ? <LoadingState /> : trend.isError ? <ErrorState>{errorMessage(trend.error)}</ErrorState> :
        <ActivityChart title="Onboarding activity by Manila date" data={trend.data.map(({ date, ...point }) => ({ label: chartDate(date), ...point }))}
          series={[{ key: 'requests', label: 'Connection requests', color: '#2458a5' },
            { key: 'accounts', label: 'Client accounts created', color: '#166b61' },
            { key: 'companies', label: 'Company files created', color: '#8e5917' }]} />}
      <ActivityChart title="Connections by status" data={summary.data.connectionHealth.map(item => ({ label: item.status, count: item.count }))}
        series={[{ key: 'count', label: 'Connections', color: '#2458a5' }]} />
    </>}
    {section === 'system' && <><p>Platform API and database are responding.</p>{health}</>}
  </section>
}

export function VendorDirectory({ type, canAssignBir, canOnboard, accessOnly = false }: {
  type: Directory; canAssignBir?: boolean; canOnboard?: boolean; accessOnly?: boolean
}) {
  const [q, setQ] = useState('')
  const [page, setPage] = useState(1)
  const [period, setPeriod] = useState({ from: '', through: '' })
  const [params] = useSearchParams()
  const companyId = type === 'security' ? params.get('company') : null
  const [deleted, setDeleted] = useState(false)
  const [companyError, setCompanyError] = useState('')
  const [pendingCompany, setPendingCompany] = useState('')
  const query = new URLSearchParams({ q, page: String(page) })
  if (deleted) query.set('deleted', 'true')
  if (companyId) query.set('companyId', companyId)
  if (type === 'security') {
    if (period.from) query.set('from', period.from)
    if (period.through) query.set('through', period.through)
  }
  const results = useQuery({ queryKey: ['vendor-monitoring', type, query.toString()], queryFn: () =>
    api<Page<Row>>('/vendor/monitoring/' + type + '?' + query), retry: false })
  const headers = type === 'security' ? ['Time · Manila', 'Event', 'User', 'Company', 'Target', 'Route and outcome'] : type === 'companies'
    ? ['Code', 'Company', 'Subscriber', 'Status', 'Access'] : ['Subscriber', 'Plan', 'Status']
  async function changeCompany(row: Row) {
    if (!deleted && !window.confirm('Move ' + row.name + ' to Deleted and stop new document posting?')) return
    setCompanyError(''); setPendingCompany(row.id)
    try {
      const path = '/vendor/onboarding/' + row.subscriberId + '/companies/' + row.id
      await api(deleted ? path + '/restore' : path, deleted ? 'POST' : 'DELETE')
      if (results.data?.items.length === 1 && page > 1) setPage(page - 1)
      else await results.refetch()
    } catch (failure) { setCompanyError(errorMessage(failure)) }
    finally { setPendingCompany('') }
  }
  return <Card className={type === 'companies' ? 'workspace-card vendor-company-register' : 'workspace-card'}>
    <h2>{registerTitles[type]}</h2>
    {type === 'companies' && canOnboard && !accessOnly && <div className="access-actions" role="group" aria-label="Company register view">
      <Button variant={deleted ? 'light' : 'secondary'} aria-pressed={!deleted} onClick={() => { setDeleted(false); setPage(1) }}>Companies</Button>
      <Button variant={deleted ? 'secondary' : 'light'} aria-pressed={deleted} onClick={() => { setDeleted(true); setPage(1) }}>Deleted</Button>
    </div>}
    {companyError && <ErrorState>{companyError}</ErrorState>}
    {companyId && <Link className="text-link" to="/portal/admin/security">Show all audit events</Link>}
    <form className="connect-actions vendor-register-toolbar" onSubmit={event => {
      event.preventDefault()
      const form = new FormData(event.currentTarget)
      setPage(1)
      setQ(String(form.get('q') ?? '').trim())
      if (type === 'security') setPeriod({ from: String(form.get('from') ?? ''), through: String(form.get('through') ?? '') })
    }}>
      <Field id="vendor-directory-search" label={type === 'security' ? 'Search events' : 'Search ' + labels[type]}>
        <Input id="vendor-directory-search" name="q" type="search" maxLength={120}
          placeholder={type === 'security' ? 'User, company, action, route, or ID' : undefined} />
      </Field>
      {type === 'security' && <>
        <Field id="vendor-audit-from" label="From"><Input id="vendor-audit-from" name="from" type="date" /></Field>
        <Field id="vendor-audit-through" label="Through"><Input id="vendor-audit-through" name="through" type="date" /></Field>
      </>}
      <Button type="submit">Search</Button>
    </form>
    {results.isPending ? <LoadingState /> : results.isError ? <ErrorState>{errorMessage(results.error)}</ErrorState> :
      results.data.items.length === 0 ? <EmptyState title="No matching records">Try another search.</EmptyState> : <>
        <ScrollTable name={labels[type]}><thead><tr>{headers.map(header => <th key={header} scope="col">{header}</th>)}</tr></thead>
          <tbody>{results.data.items.map(item => <tr key={item.id}>{type === 'security' ? <>
            <td>{item.at && dateTime(item.at)}<small className="vendor-audit-detail">Event #{item.id}</small></td>
            <td>{item.action}</td>
            <td>{item.actorName ?? (item.actorId ? 'User' : 'System')}
              {item.actorId && <small className="vendor-audit-detail">{item.actorId}</small>}</td>
            <td>{item.companyName ?? '—'}
              {item.companyId && <small className="vendor-audit-detail">{item.companyId}</small>}
              {item.branchId && <small className="vendor-audit-detail">Branch {item.branchId}</small>}</td>
            <td>{item.targetName ?? (item.targetId ? 'Record' : '—')}
              {item.targetId && <small className="vendor-audit-detail">{item.targetId}</small>}</td>
            <td>{[item.method, item.statusCode].filter(Boolean).join(' ') || '—'}
              {item.endpoint && <small className="vendor-audit-detail">{item.endpoint}</small>}</td>
          </> : type === 'companies' ? <>
            <td>{item.code}</td><td>{item.name}<small className="vendor-company-register-meta">
              {item.subscriberName} · {item.status}
            </small></td><td>{item.subscriberName}</td><td><Badge>{deleted ? 'Deleted' : item.status}</Badge></td>
            <td><div className="access-actions">
              {canOnboard && !accessOnly && <Button type="button" variant="light" disabled={!!pendingCompany}
                onClick={() => void changeCompany(item)}>{deleted ? 'Restore' : 'Delete'}</Button>}
              {!deleted && canOnboard && !accessOnly && <Link className="text-link"
                to={'/portal/admin/companies?' + new URLSearchParams({ subscriber: item.subscriberId!, details: item.id })}>Edit company</Link>}
              {!deleted && canOnboard && <Link className="text-link"
                to={'/portal/admin/client-users?' + new URLSearchParams({ subscriber: item.subscriberId!, company: item.id })}>{accessOnly ? 'Manage users' : 'Client users'}</Link>}
              {!deleted && canOnboard && !accessOnly && <Link className="text-link"
                to={'/portal/admin/security?' + new URLSearchParams({ company: item.id })}>Audit activity</Link>}
              {!deleted && canOnboard && !accessOnly && <Link className="text-link"
                to={'/portal/admin/companies?' + new URLSearchParams({ subscriber: item.subscriberId!, invoicePermit: item.id })}>Invoice permit</Link>}
              {!deleted && canOnboard && !accessOnly && <Link className="text-link"
                to={'/portal/admin/companies?' + new URLSearchParams({ subscriber: item.subscriberId!, numbering: item.id })}>Document numbering</Link>}
              {!deleted && item.developmentFixture && canAssignBir && <Link className="text-link"
                to={'/portal/admin/bir-access?' + new URLSearchParams({ subscriber: item.subscriberId!, company: item.id })}>BIR Access</Link>}
            </div></td>
          </> : <><td>{item.name}</td><td>{item.planId}</td><td><Badge tone={item.status === 'Active' ? 'success' : 'neutral'}>{item.status}</Badge></td></>}</tr>)}</tbody>
        </ScrollTable>
      </>}
    {results.data && <Pagination page={page} more={results.data.hasMore} onChange={setPage} />}
  </Card>
}

function Pagination({ page, more, onChange }: { page: number; more: boolean; onChange: (page: number) => void }) {
  if (page === 1 && !more) return null
  return <div className="connect-actions">
    <Button variant="light" disabled={page === 1} onClick={() => onChange(page - 1)}>Previous</Button>
    <span>Page {page}</span><Button variant="light" disabled={!more} onClick={() => onChange(page + 1)}>Next</Button>
  </div>
}

type Grant = { id: string; userId: string; branchId?: string; rdoCode?: string; categories: string[]; reference: string;
  startsAt: string; expiresAt: string; createdAt: string; revokedAt?: string; evidence: { filename: string; sha256: string } | null }
type Access = Page<Grant> & { companyName: string; companyRdo: string | null; branches: { id: string; code: string; name: string; rdoCode: string | null }[];
  users: { userId: string; email: string; fullName: string; status: string; scope: 'company' | 'rdo' | 'grant'; rdoCode: string | null }[]; categories: string[] }

export function VendorBirAccess() {
  const [params] = useSearchParams()
  const subscriber = params.get('subscriber')
  const company = params.get('company')
  if (!subscriber || !company) return <VendorDirectory type="companies" canAssignBir />
  return <CompanyBirAccess key={subscriber + company} base={`/vendor/companies/${encodeURIComponent(subscriber)}/${encodeURIComponent(company)}/bir-access`} />
}

function CompanyBirAccess({ base }: { base: string }) {
  const client = useQueryClient()
  const [page, setPage] = useState(1)
  const [branchScope, setBranchScope] = useState('')
  const [busy, setBusy] = useState(false)
  const [message, setMessage] = useState('')
  const [error, setError] = useState('')
  const query = useQuery({ queryKey: ['vendor-bir-access', base, page], queryFn: () => api<Access>(base + '?page=' + page), retry: false })
  async function run(operation: () => Promise<unknown>, success: string) {
    setBusy(true); setError(''); setMessage('')
    try {
      await operation()
      await client.invalidateQueries({ queryKey: ['vendor-bir-access', base] })
      setMessage(success)
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }
  function provision(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = event.currentTarget
    const data = new FormData(form)
    const scope = String(data.get('rdoCode') ?? '')
    void run(async () => {
      await api(base + '/identities', 'POST', { ...Object.fromEntries(data),
        rdoCode: scope === 'assigned' ? null : scope, useCompanyGrants: scope === 'assigned' })
      form.reset()
    }, 'Fictional identity created.')
  }
  function assign(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = event.currentTarget
    const data = new FormData(form)
    const expiresAt = new Date(String(data.get('expiresAt')))
    const startsAt = data.get('startsAt') ? new Date(String(data.get('startsAt'))) : new Date()
    const evidence = data.get('evidence')
    if (evidence instanceof File && evidence.name && (evidence.size === 0 || evidence.size > 2 * 1024 * 1024)) {
      setMessage('')
      setError('Choose a fictional authorization PDF up to 2 MiB.')
      return
    }
    void run(async () => {
      const grant = { userId: data.get('userId'), branchId: data.get('branchId') || null,
        reference: data.get('reference'), categories: data.getAll('categories'),
        canExport: data.has('canExport'), startsAt: startsAt.toISOString(), expiresAt: expiresAt.toISOString() }
      if (evidence instanceof File && evidence.name) {
        const upload = new FormData()
        upload.append('metadata', JSON.stringify(grant))
        upload.append('evidence', evidence)
        await api(base + '/grants', 'POST', upload)
      } else {
        await api(base + '/grants', 'POST', grant)
      }
      form.reset()
      setBranchScope('')
    }, 'Company assignment recorded.')
  }
  if (query.isPending) return <LoadingState />
  if (query.isError) return <ErrorState>{errorMessage(query.error)}</ErrorState>
  const { branches, users, categories, items, hasMore, companyName, companyRdo } = query.data
  const registeredRdos = [...new Set([companyRdo, ...branches.map(branch => branch.rdoCode)].filter(Boolean))].sort()
  return <Card className="workspace-card">
    <Link className="text-link" to="/portal/admin/bir-access">Back to company selection</Link>
    <h2>BIR Access · {companyName}</h2><p>Development only. Assign a fictional regulator to this taxpayer and company file.</p>
    {error && <ErrorState>{error}</ErrorState>}{message && <p role="status">{message}</p>}
    <details>
      <summary>Provision fictional regulator identity</summary>
      <form className="workspace-form" onSubmit={provision}><fieldset className="connect-grid" disabled={busy}>
        <Field id="bir-fixture-name" label="Fictional name"><Input id="bir-fixture-name" name="fullName" required maxLength={100} /></Field>
        <Field id="bir-fixture-email" label="Fictional email"><Input id="bir-fixture-email" name="email" type="email" required /></Field>
        <Field id="bir-fixture-password" label="Fixture password"><Input id="bir-fixture-password" name="password" type="password" autoComplete="new-password" required /></Field>
        <Field id="bir-fixture-scope" label="User access restriction"><Select id="bir-fixture-scope" name="rdoCode">
          <option value="">This company only</option>
          <option value="assigned">Companies with explicit grants</option>
          {registeredRdos.map(rdo => <option key={rdo} value={rdo ?? ''}>RDO {rdo} only</option>)}
        </Select></Field>
        <p>Assign authorized companies below after creating the identity.</p>
        <div><Button type="submit">Create identity</Button></div>
      </fieldset></form>
    </details>
    <form className="workspace-form" onSubmit={assign}><fieldset disabled={busy} className="connect-grid">
      <Field id="bir-grant-user" label="Regulator identity"><Select name="userId" id="bir-grant-user" required>
        <option value="">Select verified identity</option>
        {users.filter(user => user.status === 'Verified').map(user => <option key={user.userId} value={user.userId}>
          {user.fullName} · {user.email} · {user.scope === 'rdo' ? 'RDO ' + user.rdoCode : user.scope === 'company' ? 'This company' : 'Assigned grants'}
        </option>)}
      </Select></Field>
      <Field id="bir-grant-branch" label="Registered branch"><Select name="branchId" id="bir-grant-branch" value={branchScope}
        onChange={event => setBranchScope(event.target.value)}>
        <option value="">Company RDO{companyRdo ? ' · ' + companyRdo : ' unavailable'}</option>
        {branches.map(branch => <option key={branch.id} value={branch.id}>
          {branch.code} · {branch.name}{branch.rdoCode ? ' · RDO ' + branch.rdoCode : ' · RDO unavailable'}
        </option>)}
      </Select></Field>
      <Field id="bir-grant-reference" label="Authorization reference"><Input id="bir-grant-reference" name="reference" required maxLength={160} /></Field>
      <Field id="bir-grant-evidence" label="Fictional signed authorization PDF (optional)">
        <Input id="bir-grant-evidence" name="evidence" type="file" accept=".pdf,application/pdf" />
      </Field>
      <Field id="bir-grant-start" label="Effective from (defaults to now)"><Input id="bir-grant-start" name="startsAt" type="datetime-local" /></Field>
      <p>The assignment uses the company or branch RDO registered on the effective date.</p>
      <Field id="bir-grant-expiration" label="Expires at"><Input id="bir-grant-expiration" name="expiresAt" type="datetime-local" required /></Field>
      <fieldset className="company-checks"><legend>Read-only record categories</legend>{categories.map(category =>
        <label key={category}><input type="checkbox" name="categories" value={category}
          disabled={!!branchScope && ['master-data', 'users', 'connections', 'templates'].includes(category)} />
          {' '}{category === 'audit' ? 'Audit log' : category.replaceAll('-', ' ')}</label>)}
        <label><input type="checkbox" name="canExport" /> Allow scoped JSON export</label>
      </fieldset>
      <div><Button type="submit">Assign access</Button></div>
    </fieldset></form>
    <h3>Assignment history</h3>
    {items.length === 0 ? <p>No assignments recorded.</p> : <ScrollTable name="BIR assignment history">
      <thead><tr>{['Identity', 'Scope', 'Reference', 'Evidence', 'Effective', 'Expires', 'Status', 'Action'].map(text => <th key={text} scope="col">{text}</th>)}</tr></thead>
      <tbody>{items.map(item => <tr key={item.id}>
        <td>{users.find(user => user.userId === item.userId)?.email ?? item.userId}</td>
        <td>{branches.find(branch => branch.id === item.branchId)?.name ?? 'Company'}{item.rdoCode ? ' · RDO ' + item.rdoCode : ''}</td>
        <td>{item.reference}</td>
        <td>{item.evidence ? <a className="text-link" href={'/api' + base + '/grants/' + item.id + '/evidence'}>
          Download {item.evidence.filename}
        </a> : '—'}</td>
        <td>{dateTime(item.startsAt)}</td><td>{dateTime(item.expiresAt)}</td>
        <td>{item.revokedAt ? 'Revoked · ' + dateTime(item.revokedAt) : new Date(item.expiresAt) <= new Date() ? 'Expired'
          : !item.rdoCode ? 'Needs RDO assignment' : new Date(item.startsAt) > new Date() ? 'Scheduled' : 'Active'}</td>
        <td>{!item.revokedAt && <Button variant="light" disabled={busy} onClick={() =>
          void run(() => api(base + '/grants/' + item.id + '/revoke', 'POST'), 'Assignment revoked.')}>Revoke assignment</Button>}</td>
      </tr>)}</tbody>
    </ScrollTable>}
    <Pagination page={page} more={hasMore} onChange={setPage} />
  </Card>
}
