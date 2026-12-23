import { useState, type ReactNode } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Building2, ChevronLeft, Cloud, Search, Store } from 'lucide-react'
import { Link, useSearchParams } from 'react-router-dom'
import { Tabs } from 'radix-ui'
import accountingSuiteLogo from '@/assets/integrations/accountingsuite.png?no-inline'
import autoCountLogo from '@/assets/integrations/autocount.png'
import lazadaLogo from '@/assets/integrations/lazada.png?no-inline'
import quickBooksLogo from '@/assets/integrations/quickbooks.png'
import shopeeLogo from '@/assets/integrations/shopee.png'
import { Badge, Button, Card, ErrorState, Field, Input, LoadingState, Select, Table } from '@/components/ui'
import { api, errorMessage, manilaTimestamp, type Branch } from '@/lib/account-api'
import { confirmedConnection, connectRoot, invoiceFromSource, type Authorization, type Connection, type ConnectionLog, type ConnectorCard, type MappingInfo, type ProviderOrder, type SourceOrder } from '@/lib/connect-api'
import { Reference } from './master-fields'
import './connect.css'
import { coverageRoot } from '@/lib/reconciliation-api'
import { MarketplaceSales } from './marketplace-sales'
import { LazadaAuthorization } from './lazada-authorization'
import { IntegrationGuide } from './integration-guide'

const catalogPath = connectRoot + '/marketplace'
const time = (value: string) => manilaTimestamp.format(new Date(value))
const label = (value: string) => value.replace(/([a-z])([A-Z])/g, '$1 $2')
const availability = (item: ConnectorCard) => item.accountingSuiteOffer?.connection?.status ??
  (item.accountingSuiteOffer?.developmentSetupAvailable ? 'Setup required' : item.availability)
const money = (value: number) => new Intl.NumberFormat('en-PH', { style: 'currency', currency: 'PHP' }).format(value)
type Settings = { base: string; master: string; branches: Branch[]; branch?: string }
type Rows<T> = { items: T[] }

function useAction() {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  async function run(action: () => Promise<void>) {
    setBusy(true); setError(''); setNotice('')
    try { await action() }
    catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }
  return { busy, error, notice, setNotice, run }
}

export function ConnectWorkspace(settings: Settings & { section: string }) {
  const [, view = 'marketplace', id, action] = settings.section.split('/')
  if (view === 'marketplace') return id
    ? <MarketplaceDetail key={id} {...settings} code={id} wizard={action === 'connect'} />
    : <Marketplace base={settings.base} />
  if (view === 'source-orders') return id ? <SourceDetail key={id} id={id} base={settings.base} /> : <SourceOrders base={settings.base} />
  if (view === 'tiktok-sales' || view === 'shopee-sales') return <MarketplaceSales key={settings.base + view}
    base={settings.base} provider={view === 'tiktok-sales' ? 'tiktok' : 'shopee'} />
  if (view === 'history') return <History base={settings.base} />
  if (view === 'connections' && id) return <ConnectionDetail key={id} {...settings} id={id} />
  return <Connections base={settings.base} mode={view} />
}

const connectorLogos = new Map([
  ['accountingsuite', accountingSuiteLogo],
  ['autocount', autoCountLogo],
  ['lazada', lazadaLogo],
  ['qbd', quickBooksLogo],
  ['qbo', quickBooksLogo],
  ['shopee', shopeeLogo],
])

function ConnectorMark({ connector }: { connector: ConnectorCard }) {
  const logo = connectorLogos.get(connector.code)
  if (logo) return <span className="connect-brand"><img src={logo} alt="" /></span>
  const Icon = connector.category === 'E-Commerce' ? Store : connector.deployment.includes('Desktop') ? Building2 : Cloud
  return <span className="connect-mark" aria-hidden="true">{connector.logoLabel || <Icon size={20} />}</span>
}
const marketplaceCategory = (category: string) => category === 'E-Commerce' ? 'commerce' : category === 'Accounting Software' ? 'accounting' : 'other'

function IntegrationRequestAction({ base, item, showAvailability = false }: { base: string; item: ConnectorCard; showAvailability?: boolean }) {
  const action = useAction()
  const cache = useQueryClient()
  return <div className="connect-stack marketplace-request">
    <div className="connect-actions">
      {item.canRequest && <Button disabled={action.busy} onClick={() => void action.run(async () => {
        await api(base + '/catalog/' + encodeURIComponent(item.code) + '/request', 'POST')
        await cache.invalidateQueries({ queryKey: ['connect', base, 'catalog'] })
      })}>{action.busy ? 'Requesting…' : item.requestStatus === 'Declined' ? 'Request again' : 'Request integration'}<span className="sr-only"> for {item.name}</span></Button>}
      {item.requestStatus && <Badge tone={item.requestStatus === 'Approved' ? 'success' : item.requestStatus === 'Pending' ? 'warning' : 'neutral'}>
        {item.requestStatus === 'Pending' ? 'Pending approval' : item.requestStatus}
      </Badge>}
      {showAvailability && <Badge tone="neutral">{availability(item)}</Badge>}
    </div>
    {action.error && <ErrorState>{action.error}</ErrorState>}
  </div>
}

function Marketplace({ base }: { base: string }) {
  const [search, setSearch] = useState('')
  const [params, setParams] = useSearchParams()
  const query = useQuery({ queryKey: ['connect', base, 'catalog'], queryFn: () => api<Rows<ConnectorCard>>(base + '/catalog'), refetchInterval: 10_000, retry: false })
  if (query.isPending) return <LoadingState label="Loading connector catalog…" />
  if (query.isError) return <ErrorState>{errorMessage(query.error)}</ErrorState>
  const categories = [['accounting', 'Accounting'], ['commerce', 'E-commerce']]
  if (query.data.items.some(item => marketplaceCategory(item.category) === 'other')) categories.push(['other', 'Other integrations'])
  const category = categories.find(([value]) => value === params.get('category'))?.[0] ?? 'accounting'
  const term = search.trim().toLowerCase()
  const items = query.data.items.filter(x => marketplaceCategory(x.category) === category &&
    [x.name, x.description, x.code, ...x.editions].join(' ').toLowerCase().includes(term))
  return <Tabs.Root value={category} onValueChange={value => setParams({ category: value })} className="marketplace-panel">
    <Tabs.List className="marketplace-tabs" aria-label="Integration categories">
      {categories.map(([value, title]) => <Tabs.Trigger key={value} value={value}>{title}</Tabs.Trigger>)}
    </Tabs.List>
    {categories.map(([value]) => <Tabs.Content key={value} value={value} className="marketplace-content">
      {value === category && <>
        <div className="marketplace-search">
          <Field id="connect-search" label="Search integrations"><Input id="connect-search" type="search" value={search}
            onChange={e => setSearch(e.target.value)} placeholder="Platform or edition" /></Field>
        </div>
        {items.length === 0 ? <p>No integrations match your search.</p> : <div className="connect-cards">
          {items.map(item => <Card className="workspace-card connect-card marketplace-card" key={item.code}>
            <div className="connect-title"><ConnectorMark connector={item} /><h3>{item.name}</h3></div>
            <Badge tone="neutral">{availability(item)}</Badge>
            <p>{item.description}</p>
            <div className="marketplace-card-actions">
              <Link className="text-link" to={catalogPath + '/' + item.code}>Connection guide<span className="sr-only"> for {item.name}</span></Link>
              <IntegrationRequestAction base={base} item={item} />
            </div>
          </Card>)}
        </div>}
      </>}
    </Tabs.Content>)}
  </Tabs.Root>
}

function MarketplaceDetail(settings: Settings & { code: string; wizard: boolean }) {
  const query = useQuery({ queryKey: ['connect', settings.base, 'catalog', settings.code],
    queryFn: () => api<ConnectorCard>(settings.base + '/catalog/' + settings.code), refetchInterval: 10_000, retry: false })
  const connections = useQuery({ queryKey: ['connect', settings.base, 'connections'],
    queryFn: () => api<Rows<Connection> & { canManage: boolean }>(settings.base + '/connections'), retry: false })
  const configured = connections.data?.canManage ? connections.data.items.filter(row =>
    row.connectorCode === settings.code && row.status !== 'Disconnected') : []
  if (query.isPending) return <LoadingState label="Loading integration…" />
  if (query.isError) return <ErrorState>{errorMessage(query.error)}</ErrorState>
  const item = query.data
  return <div className="connect-stack"><Link className="back-link" to={catalogPath + '?category=' + marketplaceCategory(item.category)}><ChevronLeft size={16} /> Back to marketplace</Link>
    {(item.tikTokSandboxAvailable || item.shopeeSandboxAvailable) && <div><Button asChild variant="light">
      <Link to={connectRoot + '/' + settings.code + '-sales'}>Seller sales dashboard</Link>
    </Button></div>}
    <Card className="workspace-card connect-stack"><div className="connect-title"><ConnectorMark connector={item} /><div>
      <h2>{item.name}</h2><p>{item.category}</p></div></div>
      <p>{item.description}</p>
      <IntegrationRequestAction base={settings.base} item={item} showAvailability />
      {item.canConnect && !settings.wizard && <div><Button asChild><Link to={catalogPath + '/' + item.code + '/connect'}>Set up approved connection</Link></Button></div>}
      {item.requestStatus === 'Approved' && !!configured.length && <div className="connect-actions">{configured.map(row => <Link className="text-link" key={row.id}
        to={connectRoot + '/connections/' + row.id}>{confirmedConnection(row) ? 'Manage ' : 'Continue setup for '}{row.name}</Link>)}</div>}
      {item.requestStatus === 'Approved' && !item.canConnect && !item.accountingSuiteOffer?.developmentSetupAvailable && !item.shopeeSandboxAvailable && !item.tikTokSandboxAvailable && !item.lazadaSandboxAvailable &&
        <p>EMBM will confirm the supported setup for this company.</p>}
    </Card>
    <IntegrationGuide item={item} />
    {item.lazadaSandboxAvailable && <LazadaAuthorization base={settings.base + '/lazada/authorization'} />}
    {item.requestStatus === 'Approved' && item.accountingSuiteOffer && <Card className="workspace-card connect-stack">
      <h3>AccountingSuite connection</h3>
      <dl className="workspace-definitions">
        <div><dt>Connection status</dt><dd>{item.accountingSuiteOffer.connection?.status ?? (item.accountingSuiteOffer.developmentSetupAvailable ? 'Setup required' : item.accountingSuiteOffer.includedInCurrentPlan ? 'Production approval required' : 'Ask EMBM eFiscal about adding this connection')}</dd></div>
        <div><dt>Windows bridge registrations</dt><dd>{item.accountingSuiteOffer.maxRegistrationsPerSubscriber} per subscriber account</dd></div>
      </dl>
      <p>Send documents from eFiscal to your approved AccountingSuite database through the Windows bridge. Enter database credentials on the Windows host.</p>
      {!!item.accountingSuiteOffer.connection?.documents.length && <>
        <dl className="workspace-definitions">
          {item.accountingSuiteOffer.connection.documents.map(route => <div key={route.documentType}>
            <dt>{label(route.documentType)}</dt><dd>{route.automatic ? 'Automatic sync' : 'Manual sync'}</dd>
          </div>)}
        </dl>
        <Link className="text-link" to={connectRoot + '/synchronization'}>View synchronization results</Link>
      </>}
      {item.accountingSuiteOffer.canReviewSubscription && <div><Button variant="light" asChild><Link to="/portal/client/subscription">Review subscription</Link></Button></div>}
    </Card>}
    {item.accountingSuiteOffer?.developmentSetupAvailable && <AccountingSuiteSetup {...settings} />}
    {item.canConnect && settings.wizard && <CompanyWizard {...settings} connector={item} />}
    <Card className="workspace-card"><details><summary>Technical details</summary>
      <dl className="workspace-definitions">
        <div><dt>Connection method</dt><dd>{item.deployment}</dd></div>
        {!!item.editions.length && <div><dt>Editions</dt><dd>{item.editions.join(', ')}</dd></div>}
        {!!item.regions.length && <div><dt>Regions</dt><dd>{item.regions.join(', ')}</dd></div>}
        {!!item.authentication.length && <div><dt>Authorization</dt><dd>{item.authentication.join(', ')}</dd></div>}
        {item.apiVersion && <div><dt>API version</dt><dd>{item.apiVersion}</dd></div>}
      </dl>
      {!!item.requirements.length && <ul>{item.requirements.map(value => <li key={value}>{value}</li>)}</ul>}
      {!!item.capabilities.length && <ul className="connect-capabilities">
      {item.capabilities.map(cap => <li key={cap.code}>{label(cap.code)} <Badge tone={cap.verification === 'Development Verified' ? 'success' : 'neutral'}>{cap.verification}</Badge></li>)}
      </ul>}
    </details></Card>
  </div>
}

type SuiteBridge = {
  id: string; installedAdapters: { code: string }[]; status: string; observedResourceId?: string
  observedSchema?: string; boundResourceId?: string; invoiceReferencesAvailable: boolean; creditMemoAvailable?: boolean; classMappingRequired?: boolean
}
type SuiteMapping = { version: number; branchId: string; customerId: string; itemId: string; unitId: string; classId?: string | null; automatic: boolean }

function AccountingSuiteSetup(settings: Settings) {
  const { base } = settings
  const [fingerprint, setFingerprint] = useState('')
  const action = useAction()
  const client = useQueryClient()
  const path = base + '/bridge/registrations'
  const query = useQuery({ queryKey: [path], queryFn: () => api<Rows<SuiteBridge>>(path), refetchInterval: 10_000, retry: false })
  const bridge = query.data?.items.find(row => row.status !== 'Revoked' && row.installedAdapters.some(adapter => adapter.code === 'accountingsuite'))
  return <Card className="workspace-card connect-stack">
    <h3 id="accountingsuite-setup">AccountingSuite Windows bridge</h3>
    {query.isPending && <LoadingState label="Loading Windows bridge…" />}
    {query.isError && <ErrorState>{errorMessage(query.error)}</ErrorState>}
    {!bridge && query.isSuccess && <form className="connect-stack" onSubmit={event => {
      event.preventDefault()
      void action.run(async () => {
        await api(path, 'POST', { publicKeyFingerprint: fingerprint, agentVersion: '1.0', installedAdapters: [{ code: 'accountingsuite', version: '1' }] })
        await client.invalidateQueries({ queryKey: [path] })
        await client.invalidateQueries({ queryKey: ['connect', base, 'catalog'] })
      })
    }}>
      <Field id="acs-key" label="Windows bridge public key fingerprint"><Input id="acs-key" value={fingerprint}
        onChange={event => setFingerprint(event.target.value)} required pattern="[A-Fa-f0-9]{64}" maxLength={64} /></Field>
      <div><Button type="submit" disabled={action.busy}>Register Windows bridge</Button></div>
    </form>}
    {bridge && <>
      <p role="status">{bridge.status === 'Bound Read Only' ? 'Infobase verified' : bridge.status}</p>
      <Field id="acs-registration" label="Registration ID"><Input id="acs-registration" value={bridge.id} readOnly /></Field>
      {bridge.status === 'Awaiting Binding' && <div><Button type="button" disabled={action.busy} onClick={() => void action.run(async () => {
        await api(path + '/' + bridge.id + '/bind-resource', 'POST', { resourceId: bridge.observedResourceId, schema: bridge.observedSchema })
        await client.invalidateQueries({ queryKey: [path] })
        await client.invalidateQueries({ queryKey: ['connect', base, 'catalog'] })
      })}>Bind the approved infobase</Button></div>}
      {bridge.status === 'Bound Read Only' && bridge.invoiceReferencesAvailable &&
        <AccountingSuiteMapping {...settings} bridge={bridge} />}
      <details><summary>Revoke Windows bridge</summary>
        <p>Revocation ends this bridge's access to company accounting jobs.</p>
        <Button type="button" variant="light" disabled={action.busy} onClick={() => void action.run(async () => {
          await api(path + '/' + bridge.id + '/revoke', 'POST')
          await client.invalidateQueries({ queryKey: [path] })
        await client.invalidateQueries({ queryKey: ['connect', base, 'catalog'] })
        })}>Revoke registration</Button>
      </details>
    </>}
    {action.error && <ErrorState>{action.error}</ErrorState>}
  </Card>
}

function AccountingSuiteMapping(settings: Settings & { bridge: SuiteBridge }) {
  const [documentType, setDocumentType] = useState('SalesInvoice')
  const path = settings.base + '/accountingsuite/mappings'
  const key = [path, settings.bridge.id, documentType]
  const parameters = new URLSearchParams({ registrationId: settings.bridge.id, documentType })
  const query = useQuery({ queryKey: key, queryFn: () => api<{ mapping: SuiteMapping | null }>(path + '?' + parameters) })
  return <div className="connect-stack">
    <Field id="acs-document-type" label="Accounting document type"><Select id="acs-document-type" value={documentType} onChange={e => setDocumentType(e.target.value)}>
      <option value="SalesInvoice">Sales Invoice</option>
      <option value="SalesOrder">Sales Order</option>
      {settings.bridge.creditMemoAvailable && <option value="CreditMemo">Credit Memo</option>}
    </Select></Field>
    <SuiteMappingContent {...settings} path={path} documentType={documentType} query={query} />
  </div>
}

function SuiteMappingContent(settings: Settings & {
  bridge: SuiteBridge; path: string; documentType: string;
  query: { isPending: boolean; isError: boolean; error: unknown; data?: { mapping: SuiteMapping | null } }
}) {
  const { query } = settings
  if (query.isPending) return <LoadingState label="Loading AccountingSuite mapping…" />
  if (query.isError) return <ErrorState>{errorMessage(query.error)}</ErrorState>
  const initial = query.data?.mapping ?? null
  return <SuiteMappingForm key={settings.documentType + (initial?.version ?? 0)} {...settings} initial={initial} />
}

function SuiteMappingForm({ base, master, branches, branch, bridge, path, documentType, initial }: Settings & {
  bridge: SuiteBridge; path: string; documentType: string; initial: SuiteMapping | null
}) {
  const [branchId, setBranch] = useState(initial?.branchId ?? branch ?? '')
  const [customerId, setCustomer] = useState(initial?.customerId ?? '')
  const [itemId, setItem] = useState(initial?.itemId ?? '')
  const [unitId, setUnit] = useState(initial?.unitId ?? '')
  const [classId, setClass] = useState(initial?.classId ?? '')
  const requiresClass = bridge.classMappingRequired || branches.some(option => option.id === branchId && option.requireClass)
  const [automatic, setAutomatic] = useState(initial?.automatic ?? false)
  const action = useAction()
  const client = useQueryClient()
  const documentLabel = documentType === 'SalesInvoice' ? 'Sales Invoice' : documentType === 'SalesOrder' ? 'Sales Order' : 'Credit Memo'
  return <form className="connect-stack" onSubmit={event => {
    event.preventDefault()
    void action.run(async () => {
      await api(path, 'PUT', { registrationId: bridge.id, branchId, customerId, itemId, unitId,
        expectedVersion: initial?.version ?? 0, enableAutomatic: automatic, documentType, classId: classId || null })
      await client.invalidateQueries({ queryKey: [path, bridge.id, documentType] })
      await client.invalidateQueries({ queryKey: ['connect', base] })
    })
  }}>
    <h4>{documentLabel} mapping{initial ? ' · Version ' + initial.version : ''}</h4>
    <p>Choose the eFiscal records that correspond to the approved AccountingSuite control invoice.</p>
    <div className="connect-grid">
      <Field id="acs-branch" label="Branch"><Select id="acs-branch" value={branchId} required disabled={!!initial} onChange={e => setBranch(e.target.value)}>
        <option value="">Select a branch</option>{branches.map(value => <option key={value.id} value={value.id}>{value.code} · {value.name}</option>)}
      </Select></Field>
      <Reference base={master} id="acs-customer" kind="customers" label="Company customer" required value={customerId} onChange={setCustomer} />
      <Reference base={master} id="acs-item" kind="items" label="Company item" required value={itemId} onChange={setItem} />
      <Reference base={master} id="acs-unit" kind="units" label="Company unit" required value={unitId} onChange={setUnit} />
      <Reference base={master} id="acs-class" kind="dimensions" dimensionType="Class" label="Company Class"
        required={requiresClass} value={classId} onChange={setClass} emptyLabel={requiresClass ? 'Select a Class' : 'Optional'} />
    </div>
    <label><input type="checkbox" checked={automatic} onChange={event => setAutomatic(event.target.checked)} /> Queue new {documentLabel}s automatically</label>
    <div><Button type="submit" disabled={action.busy || !branchId || requiresClass && !classId}>Approve {documentLabel} mapping</Button></div>
    {action.error && <ErrorState>{action.error}</ErrorState>}
  </form>
}

function CompanyWizard({ base, connector, branches, branch }: Settings & { connector: ConnectorCard }) {
  const [authorization, setAuthorization] = useState<Authorization>()
  const [resource, setResource] = useState('')
  const [selectedBranch, setSelectedBranch] = useState(branch ?? '')
  const [name, setName] = useState('')
  const [binding, setBinding] = useState<Connection>()
  const action = useAction()
  const store = connector.category === 'E-Commerce'
  return <Card className="workspace-card connect-stack">
    <h3>Connect {store ? 'a development store' : 'a development company file'}</h3>
    <p>Use a fictional account for this connection. Setup requires an external resource, a successful test and a company mapping.</p>
    {!authorization && <div><Button type="button" disabled={action.busy} onClick={() => void action.run(async () =>
      setAuthorization(await api<Authorization>(base + '/catalog/' + connector.code + '/authorize', 'POST')))}>Authorize demo account</Button></div>}
    {authorization && !binding && <form className="connect-stack" onSubmit={event => {
      event.preventDefault()
      void action.run(async () => setBinding(await api<Connection>(base + '/connections', 'POST', {
        versionId: authorization.versionId, proof: authorization.proof, resourceId: resource, name, branchId: selectedBranch || null,
      })))
    }}>
      <p>Authorized account {authorization.account.name}</p>
      <div className="connect-grid">
        <Field id="connect-resource" label={store ? 'External store' : 'External company file'}><Select id="connect-resource" value={resource} required onChange={e => {
          setResource(e.target.value); setName(authorization.account.resources.find(x => x.id === e.target.value)?.name ?? '')
        }}><option value="">Select a resource</option>{authorization.account.resources.map(x => <option key={x.id} value={x.id}>{x.name}</option>)}</Select></Field>
        <Field id="connect-name" label="Connection name"><Input id="connect-name" value={name} required maxLength={100} onChange={e => setName(e.target.value)} /></Field>
        <Field id="connect-branch" label="Branch scope"><Select id="connect-branch" value={selectedBranch} onChange={e => setSelectedBranch(e.target.value)}>
          <option value="">Company-wide</option>{branches.map(x => <option value={x.id} key={x.id}>{x.code} · {x.name}</option>)}</Select></Field>
      </div>
      <div><Button type="submit" disabled={action.busy}>Bind to this eFiscal company</Button></div>
    </form>}
    {binding && <div className="connect-actions"><Badge tone="success">Company binding created</Badge>
      <Button asChild><Link to={connectRoot + '/connections/' + binding.id}>Continue to test and mapping</Link></Button></div>}
    {action.error && <ErrorState>{action.error}</ErrorState>}
  </Card>
}

function Connections({ base, mode }: { base: string; mode: string }) {
  const [resourceType, setResourceType] = useState('')
  const query = useQuery({ queryKey: ['connect', base, 'connections'], queryFn: () => api<Rows<Connection> & { canManage: boolean }>(base + '/connections'), retry: false })
  if (query.isPending) return <LoadingState label="Loading company connections…" />
  if (query.isError) return <ErrorState>{errorMessage(query.error)}</ErrorState>
  const showFilter = mode === 'connections' && new Set(query.data.items.map(row => row.resourceType)).size > 1
  const filter = mode === 'stores' ? 'Store' : mode === 'company-files' ? 'CompanyFile' : showFilter ? resourceType : ''
  const rows = query.data.items.filter(row => confirmedConnection(row) && (!filter || row.resourceType === filter))
  return <div className="connect-stack"><Card className="workspace-card"><h2>{mode === 'stores' ? 'Connected stores' : mode === 'company-files' ? 'External company files' : 'Company connections'}</h2>
    <p>Connections are scoped to the selected eFiscal company and pinned to their approved connector version.</p>
    <Link className="text-link" to={catalogPath}>Browse Integration Marketplace</Link>
    {showFilter && <Field id="connection-type" label="Connection type"><Select id="connection-type" value={resourceType} onChange={event => setResourceType(event.target.value)}>
      <option value="">All connections</option><option value="CompanyFile">Accounting systems</option><option value="Store">Stores</option>
    </Select></Field>}
  </Card>{rows.length ? <Card className="workspace-card"><ScrollTable name="Company connections">
    <thead><tr><th>Connection</th><th>External resource</th><th>Status</th><th>Version</th></tr></thead>
    <tbody>{rows.map(x => <tr key={x.id}><td>{query.data.canManage
      ? <Link className="text-link" to={connectRoot + '/connections/' + x.id}>{x.name}</Link> : x.name}</td>
      <td>{x.externalResourceName}</td><td><Badge tone={x.status === 'Connected' ? 'success' : 'neutral'}>{x.status}</Badge></td>
      <td>{x.connector} · v{x.version}{x.development && <div><Badge tone="warning">Development connection</Badge></div>}</td></tr>)}</tbody>
  </ScrollTable></Card> : <Card className="workspace-card"><p>No connections in this view.</p></Card>}</div>
}

function ConnectionDetail({ base, master, branches, branch, id }: Settings & { id: string }) {
  const [scenario, setScenario] = useState('success')
  const [search, setSearch] = useState('')
  const [orders, setOrders] = useState<{ order: ProviderOrder; key: string | null }[]>()
  const client = useQueryClient()
  const action = useAction()
  const list = useQuery({ queryKey: ['connect', base, 'connections'],
    queryFn: () => api<Rows<Connection> & { canManage: boolean }>(base + '/connections'), retry: false })
  if (list.isPending) return <LoadingState label="Loading connection…" />
  if (list.isError) return <ErrorState>{errorMessage(list.error)}</ErrorState>
  const link = list.data.items.find(x => x.id === id)
  if (!link || !list.data.canManage) return <ErrorState>This company connection is unavailable.</ErrorState>
  if (link.connectorCode === 'accountingsuite') return <div className="connect-stack">
    <Link className="back-link" to={catalogPath + '/accountingsuite'}><ChevronLeft size={16} /> AccountingSuite in Marketplace</Link>
    <AccountingSuiteSetup base={base} master={master} branches={branches} branch={branch} />
  </div>
  const path = base + '/connections/' + link.id
  async function refresh() { await client.invalidateQueries({ queryKey: ['connect', base] }) }
  function post(method: string, body?: object, message?: string) {
    void action.run(async () => {
      await api(path + '/' + method, 'POST', body)
      await refresh()
      if (message) action.setNotice(message)
    })
  }
  return <div className="connect-stack">
    <Link className="back-link" to={confirmedConnection(link) ? connectRoot + '/connections' : catalogPath + '/' + link.connectorCode}>
      <ChevronLeft size={16} /> {confirmedConnection(link) ? 'Back to connections' : 'Back to marketplace'}
    </Link>
    <Card className="workspace-card"><h2>{link.name}</h2><div className="connect-actions">
      <Badge tone={link.status === 'Connected' ? 'success' : 'warning'}>{link.status}</Badge>
      {link.development && <Badge tone="warning">Development connection</Badge>}</div>
      <dl className="workspace-definitions">
        <div><dt>External resource</dt><dd>{link.externalResourceName}</dd></div><div><dt>Connector version</dt><dd>{link.connector} · v{link.version}</dd></div>
        <div><dt>Authorization</dt><dd>{link.authorization}</dd></div><div><dt>Mapping</dt><dd>{link.mappingStatus}{link.mappingVersion ? ' · v' + link.mappingVersion : ''}</dd></div>
        <div><dt>Last successful test</dt><dd>{link.lastSuccessfulTest ? time(link.lastSuccessfulTest) : '—'}</dd></div>
        {link.lastError && <div><dt>Last test result</dt><dd>{label(link.lastError)}</dd></div>}
      </dl>
      {confirmedConnection(link) && link.development && link.resourceType === 'CompanyFile' && <Link className="text-link" to={coverageRoot + '/' + link.id}>Configure reconciliation coverage</Link>}
      {action.error && <ErrorState>{action.error}</ErrorState>}{action.notice && <p role="status">{action.notice}</p>}
      {link.status !== 'Suspended' && link.authorization === 'Authorized' && <div className="connect-actions">
        <Field id="mock-test" label="Development test scenario"><Select id="mock-test" value={scenario} onChange={e => setScenario(e.target.value)}>
          <option value="success">Successful connection</option><option value="authentication">Failed authentication</option>
          <option value="timeout">Timeout</option><option value="capability">Unavailable capability</option></Select></Field>
        <Button disabled={action.busy} onClick={() => post('test', { scenario })}>Test connection</Button>
        {link.status !== 'Connected' && <Button disabled={action.busy || !link.mappingVersion || !link.lastSuccessfulTest} onClick={() => post('activate')}>Activate connection</Button>}
      </div>}
      <div className="connect-actions">
        {link.status !== 'Disconnected' && <Button variant="light" disabled={action.busy} onClick={() => post('disconnect')}>Disconnect</Button>}
        {link.status !== 'Suspended' && link.authorization !== 'Authorized' && <Button variant="light" disabled={action.busy} onClick={() => void action.run(async () => {
          const authorization = await api<Authorization>(base + '/catalog/' + link!.connectorCode + '/authorize?connection=' + id, 'POST')
          await api(path + '/reauthorize', 'POST', { proof: authorization.proof }); await refresh()
        })}>Reauthorize demo account</Button>}
      </div>
    </Card>
    {link.authorization === 'Authorized' && link.status !== 'Suspended' && <Mapping key={link.mappingVersion ?? 0} path={path} master={master} link={link} refresh={refresh} />}
    {confirmedConnection(link) && link.capabilities?.includes(link.resourceType === 'Store' ? 'OrderRead' : 'SalesOrderRead') && (link.resourceType === 'Store' ?
      <Card className="workspace-card"><h3>Orders from this store</h3><p>Import eligible synthetic records to the source order register.</p>
        <div className="connect-actions"><Button disabled={action.busy} onClick={() => void action.run(async () => {
          const result = await api<{ imported: number; alreadyPresent: number; updated: number }>(path + '/import-orders', 'POST')
          await refresh(); action.setNotice(result.imported + ' imported · ' + result.alreadyPresent + ' already present' +
            (result.updated ? ' · ' + result.updated + ' status updates' : ''))
        })}>Retrieve marketplace orders</Button>
          <Button variant="light" disabled={action.busy} onClick={() => void action.run(async () => {
            const result = await api<{ updated: number; imported: number }>(path + '/import-orders?scenario=RefundUpdate', 'POST')
            await refresh(); action.setNotice(result.updated + ' status updates · ' + result.imported + ' imported')
          })}>Test a source refund update</Button><Link className="text-link" to={connectRoot + '/source-orders'}>Open Source Orders</Link></div>
      </Card> :
      <Card className="workspace-card"><h3>External Sales Orders</h3>
        <form className="connect-actions" onSubmit={event => {
          event.preventDefault()
          void action.run(async () => setOrders((await api<Rows<{ order: ProviderOrder; key: string | null }>>(path + '/sales-orders?q=' + encodeURIComponent(search))).items))
        }}><Field id="external-reference" label="External Sales Order number"><Input id="external-reference" type="search" value={search}
          onChange={e => setSearch(e.target.value)} placeholder="Example EXT-SO-MNL-1001" maxLength={70} /></Field>
          <Button type="submit" disabled={action.busy}><Search size={15} /> Find Sales Orders</Button></form>
        {orders && (orders.length ? orders.map(({ order, key }) => <details className="connect-order" key={order.id}>
          <summary>{order.reference} · {order.status}</summary><OrderSummary order={order} />
          {key && <Button asChild><Link to={invoiceFromSource(key)}>Use in Sales Invoice</Link></Button>}
        </details>) : <p>No matching Sales Orders.</p>)}
      </Card>)}
  </div>
}

function Mapping({ path, master, link, refresh }: { path: string; master: string; link: Connection; refresh: () => Promise<void> }) {
  const query = useQuery({ queryKey: ['connect-mapping', path, link.mappingVersion], queryFn: () => api<MappingInfo>(path + '/mapping'), retry: false })
  if (query.isPending) return <LoadingState label="Loading field metadata…" />
  if (query.isError) return <ErrorState>{errorMessage(query.error)}</ErrorState>
  return <MappingForm path={path} master={master} link={link} refresh={refresh} metadata={query.data} />
}

function MappingForm({ path, master, link, refresh, metadata }: { path: string; master: string; link: Connection; refresh: () => Promise<void>; metadata: MappingInfo }) {
  const saved = metadata.versions[0]
  const [customer, setCustomer] = useState(saved?.customerId ?? '')
  const [item, setItem] = useState(saved?.itemId ?? '')
  const [unit, setUnit] = useState(saved?.unitId ?? '')
  const [shipping, setShipping] = useState(saved?.shippingItemId ?? '')
  const [sellerDiscount, setSellerDiscount] = useState(saved?.sellerDiscountGroupId ?? '')
  const action = useAction()
  return <Card className="workspace-card"><h3>Company field mapping</h3><p>{metadata.template} maps fixture codes to this company’s records.</p>
    <form className="connect-stack" onSubmit={event => {
      event.preventDefault()
      void action.run(async () => {
        await api(path + '/mapping', 'PUT', { customerId: customer, itemId: item, unitId: unit, shippingItemId: shipping || null, sellerDiscountGroupId: sellerDiscount || null, expectedVersion: link.mappingVersion ?? 0 })
        await refresh()
      })
    }}><div className="connect-grid">
      <Reference base={master} id="map-customer" kind="customers" label="Company customer" required value={customer} onChange={setCustomer} />
      <Reference base={master} id="map-item" kind="items" label="Company item" required value={item} onChange={setItem} />
      <Reference base={master} id="map-unit" kind="units" label="Company base unit" required value={unit} onChange={setUnit} />
      {link.resourceType === 'Store' && <>
        <Reference base={master} id="map-shipping" kind="items" label="Approved shipping service" value={shipping} onChange={setShipping} />
        <Reference base={master} id="map-discount" kind="discount-groups" label="Seller-funded line discount" value={sellerDiscount} onChange={setSellerDiscount} />
      </>}
    </div>{action.error && <ErrorState>{action.error}</ErrorState>}
      <div><Button type="submit" disabled={action.busy}>Save mapping version</Button></div></form>
    <details className="connect-order"><summary>External field metadata</summary><ScrollTable name="External field metadata">
      <thead><tr><th>Location</th><th>Field</th><th>Type</th><th>Required</th><th>Allowed values</th></tr></thead>
      <tbody>{metadata.fields.map(x => <tr key={x.location + x.name}><td>{x.location}</td><td>{x.name}</td><td>{x.type}</td>
        <td>{x.required ? 'Yes' : 'No'}</td><td>{x.allowedValues?.join(', ') ?? '—'}</td></tr>)}</tbody>
    </ScrollTable></details>
  </Card>
}

function SourceOrders({ base }: { base: string }) {
  const [search, setSearch] = useState('')
  const query = useQuery({ queryKey: ['connect', base, 'source-orders'], queryFn: () => api<Rows<SourceOrder>>(base + '/source-orders'), retry: false })
  if (query.isPending) return <LoadingState label="Loading source orders…" />
  if (query.isError) return <ErrorState>{errorMessage(query.error)}</ErrorState>
  const rows = query.data.items.filter(x => [x.shop, x.reference, x.status].join(' ').toLowerCase().includes(search.trim().toLowerCase()))
  return <Card className="workspace-card connect-stack"><h2>Marketplace source orders</h2>
    <p>These records supply order references for a new Sales Invoice. Select an eligible order to begin invoicing.</p>
    <Field id="source-filter" label="Search source orders"><Input id="source-filter" type="search" value={search} onChange={e => setSearch(e.target.value)} /></Field>
    {rows.length ? <ScrollTable name="Marketplace source order register">
      <thead><tr><th>Reference</th><th>Store</th><th>Order date</th><th>Status</th><th>Currency</th></tr></thead>
      <tbody>{rows.map(row => <tr key={row.id}><td><Link className="text-link" to={connectRoot + '/source-orders/' + row.id}>{row.reference}</Link></td>
        <td>{row.shop}</td><td>{row.date}</td><td>{row.status}</td><td>{row.currency}</td></tr>)}</tbody>
    </ScrollTable> : <p>No source orders in this view.</p>}</Card>
}

function SourceDetail({ base, id }: { base: string; id: string }) {
  const query = useQuery({ queryKey: ['connect', base, 'source-orders', id],
    queryFn: () => api<{ record: SourceOrder; relatedInvoices: { id: string; number: string }[] }>(base + '/source-orders/' + id), retry: false })
  if (query.isPending) return <LoadingState label="Loading source order…" />
  if (query.isError) return <ErrorState>{errorMessage(query.error)}</ErrorState>
  const row = query.data.record
  return <Card className="workspace-card connect-stack"><Link className="back-link" to={connectRoot + '/source-orders'}><ChevronLeft size={16} /> Back to Source Orders</Link>
    <h2>{row.reference}</h2><p>{row.provider} · {row.shop} · {row.status}</p><p>Retrieved {time(row.retrievedAt)}</p>
    <OrderSummary order={row.order} />
    {row.key && query.data.relatedInvoices.length === 0 && <div><Button asChild><Link to={invoiceFromSource(row.key)}>Use in Sales Invoice</Link></Button></div>}
    {!!query.data.relatedInvoices.length && <div><h3>Related Sales Invoices</h3><ul>{query.data.relatedInvoices.map(invoice =>
      <li key={invoice.id}><Link className="text-link" to={'/portal/client/documents/SalesInvoice/' + invoice.id}>{invoice.number}</Link></li>)}</ul></div>}
  </Card>
}

function OrderSummary({ order }: { order: ProviderOrder }) {
  return <div className="connect-stack">
    <p>{order.customerName} · {order.orderedOn} · {order.currency}</p>
    <ScrollTable name="External order lines"><thead><tr><th>Item</th><th>Quantity</th><th>Invoiceable</th><th>Unit price</th><th>Discount</th><th>Tax reference</th></tr></thead>
      <tbody>{order.lines.map(line => <tr key={line.id}><td>{line.itemCode} · {line.description}</td><td>{line.quantity}</td>
        <td>{line.invoiceableQuantity}</td><td>{money(line.price)}</td><td>{money(line.discount)}</td><td>{line.taxCode ?? '—'}</td></tr>)}</tbody></ScrollTable>
    {order.shipping > 0 && <p>Source shipping charge {money(order.shipping)}</p>}
    {order.refund > 0 && <p>Source refund {money(order.refund)}</p>}
  </div>
}

function History({ base }: { base: string }) {
  const query = useQuery({ queryKey: ['connect', base, 'history'], queryFn: () => api<Rows<ConnectionLog>>(base + '/history'), retry: false })
  if (query.isPending) return <LoadingState label="Loading connection history…" />
  if (query.isError) return <ErrorState>{errorMessage(query.error)}</ErrorState>
  return <Card className="workspace-card"><h2>Company connection history</h2>{query.data.items.length ?
    <ScrollTable name="Connection audit history"><thead><tr><th>Connection</th><th>Event</th><th>Time</th></tr></thead>
      <tbody>{query.data.items.map((row, index) => <tr key={row.id + row.at + index}><td>{row.connection}</td>
        <td>{label(row.action.replace('Connections.', ''))}</td><td>{time(row.at)}</td></tr>)}</tbody></ScrollTable> : <p>No connection activity yet.</p>}
  </Card>
}

export function ScrollTable({ name, children }: { name: string; children: ReactNode }) {
  return <div className="connect-table" role="region" aria-label={name} tabIndex={0}><Table>{children}</Table></div>
}

