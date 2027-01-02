import { useEffect, useId, useRef, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { WorkspaceAppearance } from '@/components/workspace-appearance'
import { Building2, ChevronDown, Database, FileText, LogOut, Menu, Settings, ShieldCheck, Store, Users, Wallet } from 'lucide-react'
import { Link, NavLink, Navigate, useLocation, useNavigate } from 'react-router-dom'
import { Brand } from '@/components/brand'
import { PageLoading } from '@/components/page-loading'
import { CompanyDeliverySettings } from './company-delivery'
import { CompanyAudit } from './company-audit'
import { DocumentsWorkspace } from './documents'
import { mayChangeDocumentContext } from './document-form'
import { Badge, Button, Card, Dialog, DialogContent, DialogTrigger, ErrorState, LoadingState, Money } from '@/components/ui'
import { api, errorMessage, sessionQuery, type ActiveContext, type Branch, type CompanyDetails, type CompanyList, type PendingSubscription, type RdoReference, type Session, type Subscriber, type WorkspaceData } from '@/lib/account-api'
import { billingPeriods, catalogQuery, demoPlan, isTestOffer } from '@/lib/subscriptions'
import { BillingWorkspace, CheckoutButton, HostedCheckout, TestSubscriptionButton } from './billing'
import { MasterData } from './master-data'
import { ConnectWorkspace } from './connect'
import { confirmedConnection, type Connection } from '@/lib/connect-api'
import { FieldMapping, ReferenceMapping } from './field-mapping'
import { Synchronization } from './accounting-sync'
import { ReconciliationWorkspace } from './reconciliation'
import { ReconciliationCoverage } from './reconciliation-coverage'
import { ReportingContinuity, TaxpayerPortability, TaxpayerPreservation } from './taxpayer-governance'
import { CompanyDashboard } from './company-dashboard'
import { AccountingReports } from './accounting-reports'
import { ProviderBilling } from './provider-billing'
import { RegulatoryAuthorizationWorkspace } from './regulatory-authorization'
import { BranchSettings, RdoHistory, SecuritySettings, UserSettings } from './workspace-settings'
import './workspace.css'

const links = [
  { path: '', label: 'Dashboard', icon: Building2 },
  { path: 'subscription', label: 'Subscription', icon: Wallet, billing: true },
  { path: 'credits', label: 'Save & Send Credits', icon: Wallet, billing: true },
  { path: 'billing-history', label: 'Billing History', icon: FileText, billing: true },
  { path: 'provider-billing', label: 'Provider Billing Records', icon: FileText, billing: true, more: true },
  { path: 'company', label: 'Company Profile', icon: FileText, grant: 'Company.Manage' },
  { path: 'documents', label: 'Sales', icon: FileText },
  { path: 'documents/SalesInvoice', label: 'Sales Invoices', icon: FileText, grant: 'Invoice.View' },
  { path: 'documents/CreditMemo', label: 'Credit Memos', icon: FileText, grant: 'CreditMemo.View' },
  { path: 'documents/SalesOrder', label: 'Sales Orders', icon: FileText, grant: 'SalesOrder.View' },
  { path: 'documents/numbering', label: 'Document Numbering', icon: Settings, grant: 'Company.Manage', more: true },
  { path: 'documents/delivery', label: 'Email Delivery History', icon: FileText, grant: 'Invoice.View', more: true },
  { path: 'master-data', label: 'Master Data', icon: Database, grant: 'MasterData.View' },
  { path: 'integrations/marketplace', label: 'Integration Marketplace', icon: Settings, integration: true },
  { path: 'integrations/accountingsuite', label: 'AccountingSuite Settings', icon: Settings, integration: true, grant: 'Integration.Manage' },
  { path: 'integrations/connections', label: 'My Connections', icon: Database, integration: true },
  { path: 'integrations/company-files', label: 'Accounting Software', icon: Building2, integration: true, grant: 'Company.View' },
  { path: 'integrations/stores', label: 'E-commerce', icon: Store, integration: true, grant: 'Company.View' },
  { path: 'integrations/field-mapping', label: 'Field Mapping', icon: Settings, integration: true, grant: 'Mapping.Manage', fixture: true, more: true },
  { path: 'integrations/reference-mapping', label: 'Reference Mapping', icon: Database, integration: true, grant: 'Mapping.Manage', fixture: true, more: true },
  { path: 'integrations/synchronization', label: 'Synchronization Center', icon: FileText, integration: true, grant: 'Integration.Manage', fixture: true },
  { path: 'integrations/source-orders', label: 'Source Orders', icon: FileText, integration: true, grant: 'Integration.Manage', more: true },
  { path: 'integrations/history', label: 'Connection Activity', icon: FileText, integration: true, grant: 'Integration.Manage', more: true },
  { path: 'integrations/reconciliation-settings', label: 'Reconciliation Settings', icon: Settings, integration: true, grant: 'Reconciliation.ManageCoverage', fixture: true, more: true },
  { path: 'reconciliation', label: 'Reconciliation', icon: ShieldCheck, grant: 'Reconciliation.View', fixture: true },
  { path: 'reports', label: 'Accounting Reports', icon: FileText },
  { path: 'reports/audit', label: 'Company Audit Trail', icon: FileText, grant: 'Reports.View' },
  { path: 'portability', label: 'Data Portability', icon: Database, compliance: true, grant: 'Documents.Export', more: true },
  { path: 'continuity', label: 'Reporting Continuity', icon: ShieldCheck, compliance: true, grant: 'Reports.View', more: true },
  { path: 'preservation', label: 'Record Preservation', icon: ShieldCheck, compliance: true, grant: 'Reports.View', more: true },
  { path: 'regulatory-authorizations', label: 'Regulatory Authorizations', icon: ShieldCheck, compliance: true, grant: 'Regulatory.Evidence.View' },
  { path: 'delivery', label: 'SMTP / Email Configuration', icon: Settings, grant: 'Company.Manage' },
  { path: 'taxpayer', label: 'Taxpayer Registration', icon: FileText, grant: 'Company.Manage', more: true },
  { path: 'rdo', label: 'Registered RDO', icon: FileText, grant: 'Company.View', more: true },
  { path: 'branches', label: 'Branches', icon: Building2, grant: 'Branch.View' },
  { path: 'roles', label: 'Roles and Permissions', icon: ShieldCheck, more: true },
]
const root = '/portal/client'
const workspaceKey = (id: string) => ['workspace', id]
const useCompanyDetails = (path: string, enabled: boolean) =>
  useQuery({ queryKey: ['company', path], queryFn: () => api<CompanyDetails>(path), enabled })

const navigationGroups = [
  { id: 'reports', label: 'Reports', icon: FileText, paths: ['reports', 'reconciliation', 'reports/audit'] },
  { id: 'connections', label: 'Integrations', icon: Settings, paths: [] as string[] },
  { id: 'billing', label: 'Subscription', icon: Wallet, paths: [] as string[] },
  { id: 'settings', label: 'Settings', icon: Users, paths: ['company', 'documents/numbering', 'documents/delivery', 'delivery', 'rdo', 'branches'] },
]
type WorkspaceLink = typeof links[number]
const matchesSection = (path: string, section: string) => path === section || (!!path && section.startsWith(path + '/'))
const canViewSales = (grants: string[]) => grants.some(grant => ['Invoice.View', 'CreditMemo.View', 'SalesOrder.View'].includes(grant))

function integrationTools(path: string, connections: Connection[], bridge: boolean) {
  const connected = connections.filter(confirmedConnection)
  const accounting = connected.some(link => link.resourceType === 'CompanyFile')
  const stores = connected.some(link => link.resourceType === 'Store')
  switch (path) {
    case 'marketplace': return true
    case 'accountingsuite': return bridge || connected.some(link => link.connectorCode === 'accountingsuite')
    case 'connections': return connected.length > 0
    case 'company-files': return accounting
    case 'stores': return stores
    case 'field-mapping':
    case 'reference-mapping': return connected.some(link => link.development)
    case 'synchronization':
    case 'reconciliation-settings': return accounting
    case 'reconciliation': return accounting || bridge
    case 'source-orders': return connected.some(link => link.resourceType === 'Store' && link.capabilities?.includes('OrderRead'))
    case 'history': return connected.length > 0 || bridge
    default: return false
  }
}

function WorkspaceNavigation({ subscriber, grants, section, onNavigate, checkout, connections, bridge, hasBranches, groupsOnly = false }: {
  subscriber?: Subscriber; grants: string[]; section: string; onNavigate: () => void; checkout: boolean
  connections: Connection[]; bridge: boolean; hasBranches: boolean; groupsOnly?: boolean
}) {
  const menuId = useId()
  const [expanded, setExpanded] = useState<string>()
  const visible = links.filter(link => {
    if (link.path === '') return true
    if (link.path === 'documents') return canViewSales(grants)
    if (link.path === 'reports') return grants.some(grant => ['Reports.View', 'Invoice.View', 'SalesOrder.View', 'CreditMemo.View'].includes(grant))
    if (!subscriber || link.billing && subscriber.roleId !== 'owner') return false
    if (link.path === 'branches' && !hasBranches) return false
    if (link.path === 'subscription' && !checkout) return false
    if (subscriber.billing === 'manual' && link.billing && link.path !== 'credits') return false
    if (subscriber.roleId === 'client-operator')
      return ['workstations', 'documents/SalesInvoice', 'documents/CreditMemo', 'documents/SalesOrder', 'reports', 'master-data'].includes(link.path) &&
        (!link.grant || grants.includes(link.grant))
    return (!link.grant || grants.includes(link.grant)) && (!link.fixture || subscriber.developmentFixture) &&
      (!link.integration || integrationTools(link.path.split('/')[1], connections, bridge)) &&
      (link.path !== 'reconciliation' || integrationTools('reconciliation', connections, bridge))
  })
  const groups = navigationGroups.map(group => ({
    ...group,
    entries: visible.filter(link => group.id === 'connections' ? link.integration
      : group.id === 'billing' ? link.billing : group.paths.includes(link.path)),
  })).filter(group => group.entries.length)
  const activeGroup = groups.find(group => group.entries.some(link => matchesSection(link.path, section)))?.id
  const open = expanded ?? activeGroup
  const renderLink = ({ path, label, icon: Icon }: WorkspaceLink) => <NavLink key={path} end={!path}
    to={root + (path ? '/' + path : '')} onClick={onNavigate}><Icon aria-hidden="true" size={16} />{label}</NavLink>

  return <nav aria-label={groupsOnly ? 'More workspace tools' : 'Client workspace'} className="workspace-navigation">
    {!groupsOnly && <div className="workspace-primary-links">{visible.filter(link => ['', 'documents', 'master-data'].includes(link.path)).map(renderLink)}</div>}
    <div className="workspace-navigation-groups">{groups.map(({ id, label, icon: Icon, entries }) => <div key={id}>
      <button type="button" className="workspace-nav-group" aria-expanded={open === id} aria-controls={menuId + id}
        onClick={() => setExpanded(open === id ? '' : id)}>
        <Icon aria-hidden="true" size={16} /><span>{label}</span><ChevronDown aria-hidden="true" size={15} />
      </button>
      <div className="workspace-nav-children" id={menuId + id} hidden={open !== id}>
        {entries.filter(link => !link.more).map(renderLink)}
        {entries.some(link => link.more) && <details className="workspace-nav-more" open={entries.some(link => link.more && matchesSection(link.path, section)) || undefined}>
          <summary>More tools</summary>
          {entries.filter(link => link.more).map(renderLink)}
        </details>}
      </div>
    </div>)}</div>
  </nav>
}

function PendingPayment({ pending }: { pending: PendingSubscription }) {
  const catalog = useQuery(catalogQuery)
  if (catalog.isPending) return <LoadingState />
  if (!catalog.data?.checkoutAvailable) return <Card className="workspace-card"><h2>Request company access</h2>
    <p>The EMBM eFiscal team reviews company requests and sets up client access.</p>
    <Link className="text-link" to="/request-connection">Request a connection</Link>
  </Card>
  if (isTestOffer(pending.planId)) {
    const demo = pending.planId === demoPlan
    const testPlan = catalog.data?.testOffers?.find(plan => plan.id === pending.planId)
    const ready = !!testPlan && (demo || !!catalog.data?.payMongoSandboxAvailable)
    return <Card className="workspace-card">
      <h2>{demo ? 'Activate your practice account' : 'Test your ₱1 subscription payment'}</h2>
      <p>Your email is verified. The offer includes one year and 5,000 Save &amp; Send Credits.</p>
      {catalog.isPending ? <LoadingState /> : catalog.isError ? <ErrorState>{errorMessage(catalog.error)}</ErrorState> :
        <><TestSubscriptionButton demo={demo} available={ready} />
          {!ready && <p>{testPlan ? 'PayMongo sandbox setup is required to open checkout.' : 'This test offer is currently unavailable.'}</p>}</>}
    </Card>
  }
  const plan = catalog.data?.plans.find(item => item.id === pending.planId)
  return <Card className="workspace-card">
    <Badge tone="warning">Pending Payment</Badge><h2>Subscription checkout</h2>
    <p>Your email is verified and your subscription selection is saved.</p>
    <dl className="workspace-definitions">
      <div><dt>Selected subscription</dt><dd>{plan?.name ?? pending.planId}</dd></div>
      <div><dt>Billing frequency</dt><dd>{billingPeriods[pending.billing].label}</dd></div>
      {plan && <div><dt>Illustrative amount</dt><dd><Money amount={plan.billing[pending.billing].price} /></dd></div>}
    </dl>
    <p>Your EMBM eFiscal administrator can set up your company after payment is verified.</p>
    {catalog.data?.checkoutAvailable ? <CheckoutButton base="/billing" purpose="InitialSubscription" disabled={!plan}>Continue to checkout</CheckoutButton>
      : catalog.isPending ? <LoadingState label="Checking checkout availability…" /> : <p>Checkout is unavailable in this environment.</p>}
  </Card>
}

function Overview({ details, subscriber, branches, active }: { details: CompanyDetails; subscriber: Subscriber; branches: Branch[]; active: ActiveContext }) {
  const rdo = details.assignments.find(item => !item.branchId && !item.effectiveUntil)
  return <Card className="workspace-card">
    <h2>{details.company.registeredName}</h2>
    <dl className="workspace-definitions">
      <div><dt>Company file</dt><dd>{details.company.code}</dd></div>
      <div><dt>Branch</dt><dd>{branches.find(branch => branch.id === active.branchId)?.name ?? 'All company branches'}</dd></div>
      <div><dt>Subscriber status</dt><dd>{subscriber.status}</dd></div>
      <div><dt>Company configuration</dt><dd>{details.configurationStatus}</dd></div>
      <div><dt>Registered RDO</dt><dd>{rdo ? rdo.code + ' · ' + rdo.name : 'Unassigned'}</dd></div>
      <div><dt>Regulatory verification</dt><dd>{details.taxpayer.verificationStatus === 'NotVerified' ? 'Not verified' : details.taxpayer.verificationStatus}</dd></div>
      <div><dt>Electronic invoice issuance</dt><dd>{details.taxpayer.issuanceStatus}</dd></div>
      <div><dt>Accounting integration</dt><dd><Link className="text-link" to={root + '/integrations'}>View connections</Link></dd></div>
    </dl>
  </Card>
}

function SubscriberWorkspace({ subscriber, active, section, connections, bridge, loadingConnections, userId }: {
  subscriber: Subscriber; active: ActiveContext | null; section: string
  connections: Connection[]; bridge: boolean; loadingConnections: boolean; userId: string
}) {
  const base = '/workspace/' + subscriber.id
  const companyPath = base + '/companies/' + active?.companyId
  const query = useQuery({ queryKey: ['companies', base], queryFn: () => api<CompanyList>(base + '/companies') })
  const canViewBranches = !!query.data?.companies.find(company => company.id === active?.companyId)?.hasBranches &&
    query.data.permissions.includes('Branch.View')
  const details = useCompanyDetails(companyPath, !!active)
  const branches = useQuery({ queryKey: ['branches', companyPath], queryFn: () => api<Branch[]>(companyPath + '/branches'), enabled: !!active })
  const rdos = useQuery({ queryKey: ['rdos', base], queryFn: () => api<RdoReference[]>(base + '/rdos'),
    enabled: section === 'taxpayer' || (section === 'branches' && canViewBranches) })
  async function refresh() {
    await Promise.all([query.refetch(), active ? details.refetch() : null, active ? branches.refetch() : null])
  }
  if (query.isPending) return <LoadingState label="Loading authorized company files…" />
  if (query.isError) return <ErrorState>{errorMessage(query.error)}</ErrorState>
  const companies = query.data
  const grants = companies.permissions
  const canEdit = subscriber.status === 'Active' && grants.includes('Company.Manage')
  const masterSection = section === 'master-data' || section.startsWith('master-data/')
  if (section === 'provider-billing') return <ProviderBilling key={subscriber.id} subscriber={subscriber.id} />
  if (['subscription', 'credits', 'billing-history'].includes(section))
    return grants.includes('Billing.View') ? <BillingWorkspace subscriber={subscriber.id} section={section} />
      : <ErrorState>Billing access is unavailable for your role.</ErrorState>
  if (['subscriber', 'profile', 'security', 'company-setup', 'roles', 'team', 'integrations/bir', 'reporting', 'onboarding'].some(path => matchesSection(path, section)))
    return <Navigate replace to={root} />
  if (section === 'workstations') return <Navigate replace to={root + '/documents'} />
  if (section === 'branches' && !canViewBranches) return <Navigate replace to={root + '/company'} />
  let content
  const [, integrationView, integrationId] = section.split('/')
  if (section.startsWith('integrations/') && integrationView !== 'marketplace' &&
    !(['tiktok-sales', 'shopee-sales'].includes(integrationView) && subscriber.developmentFixture && grants.includes('Integration.Manage')) &&
    !(integrationView === 'connections' && integrationId)) {
    if (loadingConnections) return <LoadingState label="Checking company connections…" />
    if (!integrationTools(integrationView, connections, bridge)) return <Navigate replace to={root + '/integrations/marketplace'} />
  }
  if (!active) {
    content = <Card className="workspace-card"><h2>Waiting for company setup</h2>
      <p>Your EMBM eFiscal administrator sets up your company file.</p></Card>
  } else if (details.isPending || branches.isPending || (rdos.isEnabled && rdos.isPending)) {
    content = <LoadingState label="Loading company settings…" />
  } else if (details.isError || branches.isError || rdos.isError) {
    content = <ErrorState>{errorMessage(details.error ?? branches.error ?? rdos.error)}</ErrorState>
  } else {
    const config = { path: companyPath, details: details.data, saved: refresh }
    if (masterSection)
      content = <MasterData key={companyPath} base={companyPath + '/master-data'}
        section={section.split('/')[1] ?? 'customers'} />
    else if (section === 'delivery' || section.startsWith('delivery/')) content = canEdit
      ? <CompanyDeliverySettings key={companyPath + section} companyPath={companyPath} initialSection={section.split('/')[1]} initialType={section.split('/')[2]} />
      : <ErrorState>Delivery settings require Company.Manage permission.</ErrorState>
    else if (section === 'documents' || section.startsWith('documents/'))
      content = <DocumentsWorkspace key={companyPath} base={companyPath + '/documents'} companyPath={companyPath} section={section} branch={active.branchId ?? undefined} grants={grants} />
    else if (section === 'regulatory-authorizations') content = grants.includes('Regulatory.Evidence.View')
      ? <RegulatoryAuthorizationWorkspace key={companyPath} base={companyPath + '/regulatory-authorizations'} branches={branches.data ?? []} />
      : <ErrorState>Authorization evidence is unavailable for your role.</ErrorState>
    else if (section === 'portability') content = <TaxpayerPortability key={companyPath} base={companyPath + '/portability'} />
    else if (section === 'continuity') content = <ReportingContinuity key={companyPath} base={companyPath + '/continuity'} branches={branches.data ?? []} />
    else if (section === 'preservation') content = <TaxpayerPreservation key={companyPath} base={companyPath + '/preservation'} branches={branches.data ?? []} />
    else if (section === 'reports/audit') content = grants.includes('Reports.View')
      ? <CompanyAudit key={companyPath} base={companyPath} grants={grants} /> : <ErrorState>Reporting access is unavailable for your role.</ErrorState>
    else if (['reports', 'reports/builder'].includes(section) && grants.includes('Reports.View'))
      content = <AccountingReports key={companyPath + section} base={companyPath} branch={active.branchId ?? undefined} grants={grants}
        branches={branches.data} initialCustom={section === 'reports/builder'} reconciliation={subscriber.developmentFixture && integrationTools('reconciliation', connections, bridge)} />
    else if (section === 'reports/builder') content = <ErrorState>Report Builder is unavailable for your role.</ErrorState>
    else if (section === 'reports') content = <Card className="workspace-card workspace-stack">
      <h2>Sales registers</h2>
      <p>Filter committed transactions, open the original record, or export the register to Excel.</p>
      <div className="access-actions">
        {grants.includes('SalesOrder.View') && <Link className="text-link" to={root + '/documents/SalesOrder?view=report'}>Sales Order report</Link>}
        {grants.includes('Invoice.View') && <Link className="text-link" to={root + '/documents/SalesInvoice?view=report'}>Sales Invoice report</Link>}
        {grants.includes('CreditMemo.View') && <Link className="text-link" to={root + '/documents/CreditMemo?view=report'}>Credit Memo report</Link>}
        {grants.includes('Reports.View') && <Link className="text-link" to={root + '/reports/builder'}>Build a custom report</Link>}
        {grants.includes('Reports.View') && <Link className="text-link" to={root + '/reports/audit'}>Company audit trail</Link>}
      </div>
    </Card>
    else if (section === 'reconciliation' || section.startsWith('reconciliation/'))
      content = subscriber.developmentFixture && grants.includes('Reconciliation.View') ?
        <ReconciliationWorkspace key={companyPath} base={companyPath + '/connect/reconciliation'} section={section.slice('reconciliation/'.length)}
          branches={branches.data} selectedBranch={active.branchId ?? undefined} permissions={grants} /> : <ErrorState>Reconciliation access is unavailable.</ErrorState>
    else if (section.startsWith('integrations/reconciliation-settings'))
      content = subscriber.developmentFixture && grants.includes('Reconciliation.ManageCoverage') ?
        <ReconciliationCoverage key={companyPath + section} base={companyPath + '/connect/reconciliation'} initialConnection={section.split('/')[2]} /> :
        <ErrorState>Coverage management is unavailable for your role.</ErrorState>
    else if (section.startsWith('integrations/field-mapping'))
      content = <FieldMapping base={companyPath + '/connect'} id={section.split('/')[2]} />
    else if (section === 'integrations/reference-mapping')
      content = <ReferenceMapping base={companyPath + '/connect'} />
    else if (section.startsWith('integrations/synchronization'))
      content = <Synchronization base={companyPath + '/connect'} id={section.split('/')[2]} branches={branches.data ?? []} />
    else if (section === 'integrations/accountingsuite')
      content = <ConnectWorkspace base={companyPath + '/connect'} master={companyPath + '/master-data'}
        section="integrations/marketplace/accountingsuite" branches={branches.data} branch={active.branchId ?? undefined} />
    else if (section === 'integrations' || section.startsWith('integrations/'))
      content = <ConnectWorkspace key={companyPath} base={companyPath + '/connect'} master={companyPath + '/master-data'}
        section={section} branches={branches.data ?? []} branch={active.branchId ?? undefined} />
    else if (section === 'company' || section === 'taxpayer') content = <Overview details={details.data} subscriber={subscriber} branches={branches.data} active={active} />
    else if (section === 'rdo') content = <RdoHistory details={details.data} />
    else if (section === 'branches') content = <BranchSettings key={companyPath} {...config} branches={branches.data} rdos={rdos.data ?? []} editable={false} />
    else content = <CompanyDashboard key={userId + companyPath} base={companyPath} branch={active.branchId ?? undefined}
      branches={branches.data} userId={userId} canReport={grants.includes('Reports.View')} />
  }
  return content
}

function WorkspaceShell({ user }: { user: Session }) {
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const { pathname, search, key: visitKey } = useLocation()
  const reportRegister = new URLSearchParams(search).get('view') === 'report'
  const section = pathname.slice(root.length + 1)
  const creating = /^documents\/(SalesInvoice|CreditMemo|SalesOrder)\/new$/.test(section)
  const checkoutId = section.match(/^checkout\/([\da-f-]{36})$/i)?.[1]
  const query = useQuery({ queryKey: workspaceKey(user.id), queryFn: () => api<WorkspaceData>('/workspace') })
  const checkout = useQuery(catalogQuery).data?.checkoutAvailable === true
  const [showNavigation, setNavigationVisible] = useState(true)
  const [showMobileTools, setShowMobileTools] = useState(false)
  useEffect(() => {
    const mobile = window.matchMedia('(max-width: 760px)')
    const closeOnDesktop = () => { if (!mobile.matches) setShowMobileTools(false) }
    mobile.addEventListener('change', closeOnDesktop)
    return () => mobile.removeEventListener('change', closeOnDesktop)
  }, [])
  const [error, setError] = useState('')
  const [accountDialog, setAccountDialog] = useState<'profile' | 'security'>()
  const accountMenu = useRef<HTMLDetailsElement>(null)
  const activeSubscribers = query.data?.subscribers.filter(subscriber => subscriber.status !== 'PendingPayment') ?? []
  const subscriber = activeSubscribers.find(item => item.id === query.data?.active?.subscriberId) ?? activeSubscribers[0]

  const active = query.data?.active?.subscriberId === subscriber?.id ? query.data?.active ?? null : null
  const subscriberPath = '/workspace/' + subscriber?.id
  const companyPath = subscriberPath + '/companies/' + active?.companyId
  const companies = useQuery({ queryKey: ['companies', subscriberPath], queryFn: () => api<CompanyList>(subscriberPath + '/companies'), enabled: !!subscriber })
  const company = companies.data?.companies.find(item => item.id === active?.companyId)
  const companyLogo = useCompanyDetails(companyPath, !!active).data?.company.logo
  const logo = companyLogo?.startsWith('data:image/png;base64,')
    ? <img className="workspace-company-logo" src={companyLogo} alt="" /> : null
  const grants = companies.data?.permissions ?? []
  const connectBase = companyPath + '/connect'
  const connections = useQuery({ queryKey: ['connect', connectBase, 'connections'], enabled: !!active, retry: false,
    queryFn: () => api<{ items: Connection[] }>(connectBase + '/connections') })
  const bridgePath = connectBase + '/bridge/registrations'
  const bridges = useQuery({ queryKey: [bridgePath], enabled: !!active && !!subscriber?.developmentFixture &&
    !!companies.data?.permissions.includes('Integration.Manage'), retry: false, refetchInterval: 10_000,
    queryFn: () => api<{ items: { status: string; installedAdapters: { code: string }[] }[] }>(bridgePath) })
  const connectedBridge = bridges.data?.items.some(row => row.status === 'Bound Read Only' &&
    row.installedAdapters.some(adapter => adapter.code === 'accountingsuite')) ?? false
  const credits = useQuery({ queryKey: ['commercial', subscriber?.id, 'workspace-credits'],
    queryFn: () => api<{ available: number }>(subscriberPath + '/credits'), enabled: !!subscriber, retry: false })
  const lastVisit = useRef('')
  const recordVisits = useRef(Promise.resolve())
  const branchId = active?.branchId ?? null
  const companyId = active?.companyId
  useEffect(() => {
    if (!companyId || !companies.data) return
    const visit = `${companyPath}/${branchId ?? ''}/${visitKey}`
    if (lastVisit.current === visit) return
    const [area, name, detail] = section.split('/')
    const documentId = area === 'documents' && detail && /^[\da-f-]{36}$/i.test(detail) ? detail : undefined
    const reportSection = reportRegister && area === 'documents' && name && !detail ? `reports/${name}` : null
    const target = reportSection ?? (documentId ? `documents/${name}` : links.some(link => link.path === section) ||
      area === 'master-data' || area === 'documents' ? section :
        [...links].reverse().find(link => link.path && matchesSection(link.path, section))?.path ?? section)
    if (target && !links.some(link => link.path === target) &&
      !['documents', 'master-data', 'reports', 'reporting', 'integrations'].includes(area)) return
    lastVisit.current = visit
    recordVisits.current = recordVisits.current.then(async () => {
      await api(companyPath + '/activity/navigation', 'POST', { section: target || 'overview', documentId, branchId })
      void queryClient.invalidateQueries({ queryKey: ['company-audit'] })
    }).catch(() => undefined)
  }, [branchId, companies.data, companyId, companyPath, queryClient, reportRegister, section, visitKey])

  async function signedOut() {
    queryClient.clear()
    queryClient.setQueryData(sessionQuery.queryKey, null)
    navigate('/sign-in', { replace: true })
  }
  async function logout() {
    if (!mayChangeDocumentContext()) return
    try { await recordVisits.current; await api('/auth/logout', 'POST'); await signedOut() }
    catch (failure) { setError(errorMessage(failure)) }
  }

  const navigation = { subscriber, grants, section, checkout, connections: connections.data?.items ?? [],
    bridge: connectedBridge, hasBranches: company?.hasBranches === true }
  const inMobileTools = !!section && !matchesSection('documents', section) && !matchesSection('master-data', section)
  return <main className={'portal client-workspace' + (showNavigation ? '' : ' workspace-nav-collapsed') + (creating && active ? ' workspace-creating-document' : '')} id="main-content">
    <header className="portal-header"><div className="workspace-header-context">
      {!showNavigation && <div className="workspace-collapsed-brand"><Brand home={false} /></div>}
      <Button className="workspace-desktop-toggle" variant="light" type="button" aria-expanded={showNavigation} aria-controls="client-navigation"
        onClick={() => setNavigationVisible(!showNavigation)}>{showNavigation ? 'Hide navigation' : 'Show navigation'}</Button>
      {company && <div className="workspace-company-identity">
        {logo}
        <div>
          <span className="workspace-context-name">{company.registeredName}</span>
          {credits.data && <span className="workspace-mobile-credits">{credits.data.available.toLocaleString('en-PH')} credits remaining</span>}
        </div>
      </div>}
      {subscriber?.developmentFixture && <Badge tone="warning">Evaluation workspace · Production use not authorized</Badge>}
      {!company && credits.data && <span className="workspace-mobile-credits">{credits.data.available.toLocaleString('en-PH')} credits remaining</span>}
      </div>
      <div className="workspace-header-actions">
        {credits.data && <Badge className="workspace-desktop-credits">{credits.data.available.toLocaleString('en-PH')} credits remaining</Badge>}
        <details className="workspace-account-menu" ref={accountMenu}>
          <summary><span>{user.fullName}</span></summary>
          <div className="workspace-account-actions">
            <Button variant="light" type="button" onClick={() => { accountMenu.current!.open = false; setAccountDialog('profile') }}>Personal Profile</Button>
            <Button variant="light" type="button" onClick={() => { accountMenu.current!.open = false; setAccountDialog('security') }}>Password &amp; Security</Button>
            <WorkspaceAppearance key={user.id} userId={user.id} />
            <Button variant="light" type="button" onClick={() => void logout()}><LogOut aria-hidden="true" size={16} /> Sign Out</Button>
          </div>
        </details>
      </div></header>
    <Dialog open={!!accountDialog} onOpenChange={open => { if (!open) setAccountDialog(undefined) }}>
      <DialogContent title={accountDialog === 'profile' ? 'Personal Profile' : 'Password & Security'}
        description="Settings for your signed-in account" onCloseAutoFocus={event => {
          event.preventDefault(); accountMenu.current?.querySelector('summary')?.focus()
        }}>
        {accountDialog === 'profile' ? <UserSettings user={user} refresh={async () => { await queryClient.invalidateQueries({ queryKey: sessionQuery.queryKey }) }} />
          : <SecuritySettings signedOut={signedOut} />}
      </DialogContent>
    </Dialog>
    <aside id="client-navigation" className="portal-sidebar" hidden={!showNavigation}>
      <Brand />
      {company && <div className="workspace-company-identity workspace-company-name">{logo}<span>{company.registeredName}</span></div>}
      <WorkspaceNavigation key={section} {...navigation} onNavigate={() => undefined} />
    </aside>
    <nav className="workspace-mobile-nav" aria-label="Mobile workspace">
      <NavLink to={root} end><Building2 size={20} aria-hidden="true" />Dashboard</NavLink>
      {canViewSales(grants) && <NavLink to={root + '/documents'}><FileText size={20} aria-hidden="true" />Sales</NavLink>}
      {grants.includes('MasterData.View') && <NavLink to={root + '/master-data'}><Database size={20} aria-hidden="true" />Master data</NavLink>}
      {subscriber && <Dialog open={showMobileTools} onOpenChange={setShowMobileTools}>
        <DialogTrigger asChild><button type="button" data-current={inMobileTools || undefined}><Menu size={20} aria-hidden="true" />More</button></DialogTrigger>
        <DialogContent className="workspace-mobile-sheet" title="More tools" description="Browse reports, integrations and company settings.">
          <WorkspaceNavigation key={section} {...navigation} groupsOnly onNavigate={() => setShowMobileTools(false)} />
        </DialogContent>
      </Dialog>}
    </nav>
    <div className="portal-main">
      <div className="portal-content workspace-stack">
        {(!creating || !query.data?.active) && <h1>{checkoutId && checkout ? 'Checkout' :
          [...links].reverse().find(link => matchesSection(link.path, section))?.label ?? 'Workspace'}</h1>}
        {error && <ErrorState>{error}</ErrorState>}
        {checkoutId && checkout ? <HostedCheckout key={checkoutId} id={checkoutId} />
          : query.isPending ? <LoadingState label="Loading subscriber status…" />
          : query.isError ? <ErrorState>{errorMessage(query.error)}</ErrorState>
          : subscriber ? <SubscriberWorkspace key={subscriber.id} subscriber={subscriber} section={section} userId={user.id}
            active={active} connections={connections.data?.items ?? []} bridge={connectedBridge}
            loadingConnections={connections.isLoading || bridges.isLoading} />
          : query.data.pending ? <PendingPayment pending={query.data.pending} />
          : <Card className="workspace-card"><h2>Subscriber access unavailable</h2>
            <p>{query.data.subscribers.length ? 'Your subscriber access is not active.' : 'You can join a subscriber using an invitation from its Account Owner.'}</p></Card>}
      </div>
    </div>
  </main>
}

export function ClientWorkspace() {
  const session = useQuery(sessionQuery)
  if (session.isPending || (session.isFetching && !session.isFetchedAfterMount)) return <PageLoading label="Checking your session…" />
  if (session.isError) return <main id="main-content" className="container section"><ErrorState>{errorMessage(session.error)}</ErrorState>
    <Button variant="light" onClick={() => void session.refetch()}>Try again</Button></main>
  return session.data?.kind === 'Customer' ? <WorkspaceShell key={session.data.id} user={session.data} /> : <Navigate to="/sign-in" replace />
}
