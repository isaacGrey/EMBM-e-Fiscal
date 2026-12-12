import { useState, type FormEvent } from 'react'
import { useSearchParams } from 'react-router-dom'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { api, errorMessage, manilaDate, manilaTimestamp } from '@/lib/account-api'
import { Button, Card, ErrorState, Field, Input, LoadingState, Money, Select, Table } from '@/components/ui'
import './billing.css'

type Version = { id: string; code: string; name: string; version: number; active: boolean; effectiveAt: string }
type PlanVersion = Version & { description: string; monthlyPrice: number; annualPrice: number; monthlyCredits: number; annualCredits: number
  allocationFrequency: string; companyLimit: number; userLimit: number; connectorLimit: number; integrations: string[]
  connectorCategories: string[]; features: string[]; creditValidityDays: number | null; rollover: boolean
  renewalAllowed: boolean; autoTopUpAllowed: boolean; graceDays: number }
type PackageVersion = Version & { credits: number; price: number; validityDays: number | null; eligiblePlans: string[] }
type Catalog = { plans: PlanVersion[]; packages: PackageVersion[] }
type Monitor = {
  total: number; subscriptions: { subscriberId: string; name: string; plan: string; status: string; periodEnd: string }[]
  payments: { id: string; purpose: string; status: string; amount: number; providerPaymentId: string }[]
  wallets: { id: string; subscriberId: string; available: number; projectionMismatch: boolean }[]
}
const money = (raw: FormData, field: string) => raw.get(field)
const num = (raw: FormData, field: string) => Number(raw.get(field))
const days = (raw: FormData, field: string) => raw.get(field) ? num(raw, field) : null
const list = (raw: FormData, field: string) => String(raw.get(field) ?? '').split(',').map(value => value.trim()).filter(Boolean)
const flag = (raw: FormData, field: string) => raw.get(field) === 'on'
const date = (value: string) => manilaTimestamp.format(new Date(value))
const catalogKey = ['vendor-commercial', 'catalog']

export function VendorBilling({ monitoring = false, canManage = false }: { monitoring?: boolean; canManage?: boolean }) {
  const catalog = useQuery({ queryKey: catalogKey, queryFn: () => api<Catalog>('/vendor/billing/catalog'), enabled: !monitoring, retry: false })
  const [page, setPage] = useState(1)
  const monitor = useQuery({ queryKey: ['vendor-commercial', 'monitor', page],
    queryFn: () => api<Monitor>('/vendor/billing/monitor?page=' + page), retry: false })
  return <section className="workspace-stack vendor-commercial" aria-label="Commercial management">
    {monitoring ? null : catalog.isPending ? <LoadingState /> : catalog.isError ? <ErrorState>{errorMessage(catalog.error)}</ErrorState> : <>
      <Card className="workspace-card billing-card"><h2>Plan and credit package versions</h2>
        <VersionTable items={catalog.data.plans} />
        <VersionTable items={catalog.data.packages} />
      </Card>
      {canManage && <><VersionForm kind="plans" versions={catalog.data.plans} />
        <VersionForm kind="packages" versions={catalog.data.packages} /></>}
    </>}
    <Card className="workspace-card billing-card"><h2>Commercial activity</h2>
      {monitor.isPending ? <LoadingState /> : monitor.isError ? <ErrorState>{errorMessage(monitor.error)}</ErrorState> : <>
        <h3>Subscriber subscriptions and wallets</h3>
        <div className="billing-table" role="region" aria-label="Subscriber subscriptions and wallets" tabIndex={0}><Table>
          <thead><tr>{['Subscriber', 'Plan', 'Status', 'Period ends', 'Wallet credits'].map(item => <th key={item} scope="col">{item}</th>)}</tr></thead>
          <tbody>{monitor.data.subscriptions.map(item => <tr key={item.subscriberId}><td>{item.name}</td><td>{item.plan}</td><td>{item.status}</td>
            <td>{date(item.periodEnd)}</td><td>{monitor.data.wallets.find(wallet => wallet.subscriberId === item.subscriberId)?.available ?? '—'}</td></tr>)}</tbody>
        </Table></div>
        {monitor.data.wallets.some(wallet => wallet.projectionMismatch) && <ErrorState>A wallet projection needs reconciliation.</ErrorState>}
        <h3>Payments and renewal attempts</h3>
        <div className="billing-table" role="region" aria-label="Payments and renewal attempts" tabIndex={0}><Table>
          <thead><tr>{['Reference', 'Purpose', 'Amount', 'Status'].map(item => <th key={item} scope="col">{item}</th>)}</tr></thead>
          <tbody>{monitor.data.payments.map(item => <tr key={item.id}><td>{item.providerPaymentId}</td><td>{item.purpose}</td>
            <td><Money amount={item.amount} /></td><td>{item.status}</td></tr>)}</tbody>
        </Table></div>
        {monitor.data.total > 25 && <div className="access-actions">
          <Button variant="light" disabled={page === 1} onClick={() => setPage(page - 1)}>Previous page</Button>
          <span>Page {page}</span><Button variant="light" disabled={page * 25 >= monitor.data.total} onClick={() => setPage(page + 1)}>Next page</Button>
        </div>}
      </>}
    </Card>
    {!monitoring && canManage && monitor.data && <WalletAdjustmentForm subscribers={monitor.data.subscriptions} />}
  </section>
}
type WalletSubscriber = { subscriberId: string; name: string; available: number; used: number; manual: boolean; invoiceRate: number | null }
type ManualBillingTerms = { revision: number; invoiceRate: number | null; effectiveAt: string | null }
type ManualBillingUsage = { terms: ManualBillingTerms; invoices: number; total: number; rates: { rate: number; invoices: number }[] }
const months = Array.from({ length: 12 }, (_, index) =>
  new Intl.DateTimeFormat('en-PH', { month: 'long', timeZone: 'UTC' }).format(new Date(Date.UTC(2026, index, 1))))

export function VendorCreditManagement() {
  const [params, setParams] = useSearchParams()
  const account = params.get('subscriber') ?? ''
  const [search, setSearch] = useState('')
  const [page, setPage] = useState(1)
  const [selected, setSelected] = useState('')
  const query = useQuery({ queryKey: ['vendor-commercial', 'wallets', search, page, account], retry: false,
    queryFn: () => api<{ items: WalletSubscriber[]; hasMore: boolean }>('/vendor/billing/wallets?' +
      new URLSearchParams({ q: search, page: String(page), ...(account ? { account } : {}) })) })
  const wallet = query.data?.items.find(item => item.subscriberId === (selected || account))
  return <>
    <Card className="workspace-card billing-card"><h2>Client billing</h2>
      <p>Manage each subscriber’s prepaid credits or Pay as you go terms.</p>
      <form className="connect-actions" onSubmit={event => {
        event.preventDefault(); setParams({}); setPage(1); setSelected(''); setSearch(String(new FormData(event.currentTarget).get('q')).trim())
      }}><Field id="credit-wallet-search" label="Search by subscriber or company"><Input id="credit-wallet-search" name="q" type="search" maxLength={120} /></Field>
        <Button type="submit">Search</Button></form>
      {query.isPending ? <LoadingState /> : query.isError ? <ErrorState>{errorMessage(query.error)}</ErrorState> :
        query.data.items.length ? <div className="billing-table" role="region" aria-label="Client credit wallets" tabIndex={0}><Table>
          <thead><tr><th scope="col">Subscriber</th><th scope="col">Available</th><th scope="col">Used</th><th scope="col">Billing</th><th scope="col">Action</th></tr></thead>
          <tbody>{query.data.items.map(item => <tr key={item.subscriberId}><td>{item.name}</td>
            <td>{item.available.toLocaleString('en-PH')}</td><td>{Math.abs(item.used).toLocaleString('en-PH')}</td>
            <td>{item.invoiceRate === null ? 'Prepaid credits' : 'Pay as you go'}</td>
            <td><Button type="button" variant="light" onClick={() => setSelected(item.subscriberId)}>
              {item.manual ? 'Manage billing' : 'Add credits'}</Button></td></tr>)}</tbody>
        </Table></div> : <p>No matching client wallets.</p>}
      {query.data && (page > 1 || query.data.hasMore) && <div className="access-actions">
        <Button variant="light" disabled={page === 1} onClick={() => { setPage(page - 1); setSelected('') }}>Previous page</Button>
        <Button variant="light" disabled={!query.data.hasMore} onClick={() => { setPage(page + 1); setSelected('') }}>Next page</Button>
      </div>}
    </Card>
    {wallet?.manual && <ManualClientBilling key={wallet.subscriberId} subscriber={wallet} />}
    {wallet && wallet.invoiceRate === null && <WalletAdjustmentForm key={wallet.subscriberId} subscribers={[wallet]} initial={wallet.subscriberId} />}
  </>
}

function ManualClientBilling({ subscriber }: { subscriber: WalletSubscriber }) {
  const queryClient = useQueryClient()
  const [currentYear, currentMonth] = manilaDate().split('-')
  const [year, setYear] = useState(currentYear)
  const [month, setMonth] = useState(String(Number(currentMonth)))
  const [period, setPeriod] = useState({ year, month })
  const path = '/vendor/billing/wallets/' + subscriber.subscriberId + '/manual-billing'
  const queryKey = ['vendor-commercial', 'manual-billing', subscriber.subscriberId]
  const query = useQuery({ queryKey: [...queryKey, period], retry: false, placeholderData: previous => previous,
    queryFn: () => api<ManualBillingUsage>(path + '?' + new URLSearchParams({ year: period.year, ...(period.month ? { month: period.month } : {}) })) })

  return <>
    <Card className="workspace-card billing-card"><h2>Billing terms</h2><p>{subscriber.name}</p>
      {query.isPending ? <LoadingState /> : query.isError ? <ErrorState>{errorMessage(query.error)}</ErrorState> :
        <ManualBillingForm key={query.data.terms.revision} terms={query.data.terms} save={async change => {
          await api(path, 'PUT', change)
          await Promise.all([
            queryClient.invalidateQueries({ queryKey }),
            queryClient.invalidateQueries({ queryKey: ['vendor-commercial', 'wallets'] }),
          ])
        }} />}
    </Card>
    <Card className="workspace-card billing-card"><h2>Invoice usage</h2>
      <p>Billing uses the date each Sales Invoice was posted in Philippine time. Totals are for manual billing.</p>
      <form className="connect-actions" onSubmit={event => { event.preventDefault(); setPeriod({ year, month }) }}>
        <Field id="usage-year" label="Calendar year"><Input id="usage-year" type="number" min={2000} max={9998} required
          value={year} onChange={event => setYear(event.target.value)} /></Field>
        <Field id="usage-month" label="Month"><Select id="usage-month" value={month} onChange={event => setMonth(event.target.value)}>
          <option value="">Whole year</option>
          {months.map((label, index) => <option value={index + 1} key={label}>{label}</option>)}
        </Select></Field>
        <Button type="submit" disabled={query.isFetching}>Show usage</Button>
      </form>
      {query.isFetching ? <LoadingState /> : query.isError ? <ErrorState>{errorMessage(query.error)}</ErrorState> : query.data &&
        <><h3>{period.month ? months[Number(period.month) - 1] + ' ' : ''}{period.year}</h3>
          <dl className="workspace-definitions">
            <div><dt>Billable Sales Invoices</dt><dd>{query.data.invoices.toLocaleString('en-PH')}</dd></div>
            <div><dt>Usage total</dt><dd><Money amount={query.data.total} /></dd></div>
          </dl>
          {query.data.rates.length > 1 && <Table>
            <thead><tr><th scope="col">Rate per invoice</th><th scope="col">Invoices</th></tr></thead>
            <tbody>{query.data.rates.map(row => <tr key={row.rate}>
              <td><Money amount={row.rate} /></td><td>{row.invoices.toLocaleString('en-PH')}</td>
            </tr>)}</tbody>
          </Table>}
        </>}
    </Card>
  </>
}

function ManualBillingForm({ terms, save }: { terms: ManualBillingTerms; save: (change: {
  revision: number; mode: string; invoiceRate: number | null
}) => Promise<void> }) {
  const [mode, setMode] = useState(terms.invoiceRate === null ? 'credits' : 'payAsYouGo')
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')

  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const fields = new FormData(event.currentTarget)
    setPending(true)
    setError('')
    try {
      await save({ revision: terms.revision, mode, invoiceRate: mode === 'payAsYouGo' ? num(fields, 'invoiceRate') : null })
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setPending(false) }
  }

  return <>
    <p role="status">{terms.invoiceRate === null ? 'Current terms use prepaid credits.' :
      <>Current terms charge <Money amount={terms.invoiceRate} /> per Sales Invoice.</>}
      {terms.effectiveAt && <> Effective {date(terms.effectiveAt)}.</>}</p>
    <form onSubmit={event => void submit(event)}><fieldset disabled={pending} className="billing-fields">
      <Field id="client-billing-mode" label="Billing mode"><Select id="client-billing-mode" value={mode} onChange={event => setMode(event.target.value)}>
        <option value="credits">Prepaid credits</option><option value="payAsYouGo">Pay as you go</option>
      </Select></Field>
      {mode === 'payAsYouGo' && <Field id="client-invoice-rate" label="PHP per posted Sales Invoice">
        <Input id="client-invoice-rate" name="invoiceRate" type="number" min="0.01" max="99999999.99" step="0.01"
          defaultValue={terms.invoiceRate ?? undefined} required />
      </Field>}
      <Button type="submit">Save billing terms</Button>
    </fieldset></form>
    {mode === 'payAsYouGo' && <p>Unlimited Sales Invoices. Sales Orders and Credit Memos are free to post on these terms.</p>}
    {error && <ErrorState>{error}</ErrorState>}
  </>
}

function WalletAdjustmentForm({ subscribers, initial = '' }: { subscribers: { subscriberId: string; name: string }[]; initial?: string }) {
  const client = useQueryClient()
  const [pending, setPending] = useState(false)
  const [error, setError] = useState('')
  const [complete, setComplete] = useState(false)
  async function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const element = event.currentTarget
    const form = new FormData(element)
    setPending(true); setError(''); setComplete(false)
    try {
      await api('/vendor/billing/wallets/' + form.get('subscriber') + '/adjustments', 'POST',
        { quantity: num(form, 'quantity'), reference: form.get('reference'), reason: form.get('reason') })
      element.reset()
      await client.invalidateQueries({ queryKey: ['vendor-commercial', 'monitor'] })
      await client.invalidateQueries({ queryKey: ['vendor-commercial', 'wallets'] })
      await client.invalidateQueries({ queryKey: ['vendor-monitoring', 'overview'] })
      setComplete(true)
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setPending(false) }
  }
  return <Card className="workspace-card billing-card"><h2>Authorize additional credits</h2>
    <form onSubmit={event => void submit(event)}><fieldset disabled={pending || !subscribers.length} className="billing-fields">
      <Field id="adjust-subscriber" label="Subscriber"><Select id="adjust-subscriber" name="subscriber" defaultValue={initial} required>
        <option value="">Select a subscriber</option>{subscribers.map(x => <option key={x.subscriberId} value={x.subscriberId}>{x.name} · {x.subscriberId.slice(0, 8)}</option>)}
      </Select></Field>
      <Field id="adjust-quantity" label="Additional credits"><Input id="adjust-quantity" name="quantity" type="number" min="1" max="100000" required /></Field>
      <Field id="adjust-reference" label="Approval reference"><Input id="adjust-reference" name="reference" maxLength={128} required /></Field>
      <Field id="adjust-reason" label="Reason"><Input id="adjust-reason" name="reason" maxLength={500} required /></Field>
      <Button type="submit">Record adjustment</Button>
    </fieldset></form>
    {complete && <p role="status">The adjustment is recorded in the credit ledger.</p>}
    {error && <ErrorState>{error}</ErrorState>}
  </Card>
}

function VersionTable({ items }: { items: Version[] }) {
  return <div className="billing-table" role="region" aria-label="Version history" tabIndex={0}><Table>
    <thead><tr>{['Code', 'Name', 'Version', 'Active', 'Effective date'].map(item => <th key={item} scope="col">{item}</th>)}</tr></thead>
    <tbody>{items.map(item => <tr key={item.id}><td>{item.code}</td><td>{item.name}</td><td>{item.version}</td>
      <td>{item.active ? 'Yes' : 'No'}</td><td>{date(item.effectiveAt)}</td></tr>)}</tbody>
  </Table></div>
}

function VersionForm({ kind, versions }: { kind: 'plans'; versions: PlanVersion[] } | { kind: 'packages'; versions: PackageVersion[] }) {
  const client = useQueryClient()
  const [selected, choose] = useState('')
  const [reset, setReset] = useState(0)
  const [pending, setPending] = useState(false)
  const [message, setMessage] = useState('')
  const [error, setError] = useState('')
  const item = versions.find(version => version.id === selected)
  const plan = item && 'monthlyPrice' in item ? item : undefined
  const pkg = item && 'price' in item ? item : undefined
  const title = kind === 'plans' ? 'plan' : 'package'
  const id = 'vendor-' + kind + '-'
  const text = (name: string, title: string, value?: string, required = true) => <Field id={id + name} label={title}>
    <Input id={id + name} name={name} defaultValue={value} required={required} /></Field>
  const number = (name: string, title: string, value?: number | null, min = 0, step = '1', required = true) => <Field id={id + name} label={title}>
    <Input id={id + name} name={name} type="number" min={min} step={step} defaultValue={value ?? undefined} required={required} /></Field>
  const check = (name: string, title: string, value: boolean) => <label className="acknowledgement">
    <input type="checkbox" name={name} defaultChecked={value} />{title}</label>

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    setPending(true)
    setError('')
    setMessage('')
    try {
      const effective = String(form.get('effectiveAt'))
      const effectiveAt = effective ? new Date(effective + (effective.length === 16 ? ':00' : '') + '+08:00').toISOString() : new Date().toISOString()
      const common = { code: form.get('code'), name: form.get('name'), active: flag(form, 'active'), effectiveAt }
      const data = kind === 'plans' ? { ...common, description: form.get('description'),
        monthlyPrice: money(form, 'monthlyPrice'), annualPrice: money(form, 'annualPrice'), monthlyCredits: num(form, 'monthlyCredits'),
        annualCredits: num(form, 'annualCredits'), allocationFrequency: form.get('allocationFrequency'), companyLimit: num(form, 'companyLimit'),
        userLimit: num(form, 'userLimit'), connectorLimit: num(form, 'connectorLimit'), graceDays: num(form, 'graceDays'),
        creditValidityDays: days(form, 'creditValidityDays'), integrations: list(form, 'integrations'), connectorCategories: list(form, 'connectorCategories'),
        features: list(form, 'features'), rollover: flag(form, 'rollover'), renewalAllowed: flag(form, 'renewalAllowed'),
        autoTopUpAllowed: flag(form, 'autoTopUpAllowed') } : { ...common, credits: num(form, 'credits'), price: money(form, 'price'),
        validityDays: days(form, 'validityDays'), eligiblePlans: list(form, 'eligiblePlans') }
      const saved = await api<Version>('/vendor/billing/' + kind, 'POST', data)
      await Promise.all([client.invalidateQueries({ queryKey: catalogKey }), client.invalidateQueries({ queryKey: ['billing-catalog'] })])
      choose(saved.id)
      setReset(previous => previous + 1)
      setMessage(saved.name + ' version ' + saved.version + ' saved.')
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setPending(false) }
  }
  return <Card className="workspace-card billing-card">
    <h2>Publish {title} version</h2>
    <Field id={id + 'copy'} label={'Copy a ' + title + ' version'}><Select id={id + 'copy'} value={selected} disabled={pending} onChange={event => choose(event.target.value)}>
      <option value="">New offering</option>{versions.map(version => <option value={version.id} key={version.id}>{version.name} · v{version.version}</option>)}
    </Select></Field>
    <form key={selected + reset} onSubmit={event => void save(event)}><fieldset className="billing-fields" disabled={pending}>
      {text('code', 'Code', item?.code)}
      {text('name', 'Name', item?.name)}
      <Field id={id + 'effective'} label="Effective date and time (Manila)"><Input id={id + 'effective'} name="effectiveAt" type="datetime-local" /></Field>
      {kind === 'plans' ? <>
        {text('description', 'Description', plan?.description)}
        {number('monthlyPrice', 'Monthly price (PHP)', plan?.monthlyPrice, .01, '.01')}
        {number('annualPrice', 'Annual price (PHP)', plan?.annualPrice, .01, '.01')}
        {number('monthlyCredits', 'Monthly credits', plan?.monthlyCredits)}
        {number('annualCredits', 'Annual credits', plan?.annualCredits)}
        <Field id={id + 'allocation'} label="Allocation schedule"><Select id={id + 'allocation'} name="allocationFrequency" defaultValue={plan?.allocationFrequency ?? 'period'}>
          <option value="period">At start of paid period</option><option value="monthly">Monthly within a paid period</option>
        </Select></Field>
        {number('companyLimit', 'Maximum company files', plan?.companyLimit, 1)}
        {number('userLimit', 'Maximum users', plan?.userLimit, 1)}
        {number('connectorLimit', 'Maximum connectors', plan?.connectorLimit)}
        {number('creditValidityDays', 'Credit validity in days', plan?.creditValidityDays, 1, '1', false)}
        {number('graceDays', 'Grace period in days', plan?.graceDays ?? 0)}
        {text('integrations', 'Connector codes (comma-separated)', plan?.integrations.join(', '), false)}
        {text('connectorCategories', 'Connector categories (comma-separated)', plan?.connectorCategories.join(', '), false)}
        {text('features', 'Features (comma-separated)', plan?.features.join(', '), false)}
        {check('rollover', 'Allow rollover', plan?.rollover ?? false)}
        {check('renewalAllowed', 'Allow renewals', plan?.renewalAllowed ?? true)}
        {check('autoTopUpAllowed', 'Allow automatic top-up consent', plan?.autoTopUpAllowed ?? false)}
      </> : <>
        {number('credits', 'Save & Send Credits', pkg?.credits, 1)}
        {number('price', 'Price (PHP)', pkg?.price, .01, '.01')}
        {number('validityDays', 'Validity in days', pkg?.validityDays, 1, '1', false)}
        {text('eligiblePlans', 'Eligible plan codes (comma-separated)', pkg?.eligiblePlans.join(', '), false)}
      </>}
      {check('active', 'Publish when effective', item?.active ?? true)}
      <Button type="submit">Save {title} version</Button>
    </fieldset></form>
    {message && <p role="status">{message}</p>}{error && <ErrorState>{error}</ErrorState>}
  </Card>
}

