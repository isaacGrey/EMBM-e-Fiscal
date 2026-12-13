import { useEffect, useRef, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { WorkspaceAppearance } from '@/components/workspace-appearance'
import { Building2, ChevronDown, Database, FileText, LogOut, Plus, Settings, ShieldCheck, Store, Users, Wallet } from 'lucide-react'
import { Link, NavLink, Navigate, useLocation, useNavigate } from 'react-router-dom'
import { Brand } from '@/components/brand'
import { CompanyDeliverySettings } from './company-delivery'
import { CompanySetup } from './company-setup'
import { CompanyAudit } from './company-audit'
import { DocumentsWorkspace } from './documents'
import { mayChangeDocumentContext } from './document-form'
import { Badge, Button, Card, ErrorState, Field, Input, LoadingState, Money, Select } from '@/components/ui'
import { api, errorMessage, sessionQuery, type ActiveContext, type Branch, type CompanyDetails, type CompanyList, type PendingSubscription, type RdoReference, type Session, type Subscriber, type WorkspaceData } from '@/lib/account-api'
import type { SenderData } from '@/lib/company-configuration'
import { billingPeriods, catalogQuery, demoPlan, isTestOffer } from '@/lib/subscriptions'
import { BillingWorkspace, CheckoutButton, HostedCheckout, TestSubscriptionButton } from './billing'
import { MasterData } from './master-data'
import { CompanyBirIntegration } from './company-bir-integration'
import { ConnectWorkspace } from './connect'
import { FieldMapping, ReferenceMapping } from './field-mapping'
import { Synchronization } from './accounting-sync'
import { ReconciliationWorkspace } from './reconciliation'
import { ReconciliationCoverage } from './reconciliation-coverage'
import { ReportingContinuity, TaxpayerPortability, TaxpayerPreservation } from './taxpayer-governance'
import { ReportingWorkspace } from './reporting'
import { CompanyDashboard, ReportBuilder } from './company-reports'
import { ProviderBilling } from './provider-billing'
import { RegulatoryAuthorizationWorkspace } from './regulatory-authorization'
import { BranchSettings, CompanySettings, RdoHistory, SecuritySettings, SettingsForm, TaxpayerSettings, TeamSettings, UserSettings } from './workspace-settings'
import './workspace.css'

const links = [
  { path: '', label: 'Overview', icon: Building2 },
  { path: 'subscriber', label: 'Subscriber Information', icon: Building2, more: true },
  { path: 'subscription', label: 'Subscription', icon: Wallet, billing: true },
  { path: 'credits', label: 'Save & Send Credits', icon: Wallet, billing: true },
  { path: 'billing-history', label: 'Billing History', icon: FileText, billing: true },
  { path: 'provider-billing', label: 'Provider Billing Records', icon: FileText, billing: true, more: true },
  { path: 'company', label: 'Company Profile', icon: FileText, grant: 'Company.Manage' },
  { path: 'company-setup', label: 'Company Setup', icon: Settings, grant: 'Company.Manage' },
  { path: 'workstations', label: 'Invoicing Workstations', icon: FileText },
  { path: 'documents/SalesInvoice', label: 'Sales Invoices', icon: FileText, grant: 'Invoice.View' },
  { path: 'documents/CreditMemo', label: 'Credit Memos', icon: FileText, grant: 'CreditMemo.View' },
  { path: 'documents/SalesOrder', label: 'Sales Orders', icon: FileText, grant: 'SalesOrder.View' },
  { path: 'documents/numbering', label: 'Document Numbering', icon: Settings, grant: 'Company.Manage', more: true },
  { path: 'documents/delivery', label: 'Email Delivery History', icon: FileText, grant: 'Invoice.View', more: true },
  { path: 'master-data', label: 'Master Data', icon: Database, grant: 'MasterData.View' },
  { path: 'integrations/marketplace', label: 'Integration Marketplace', icon: Settings, integration: true },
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
  { path: 'reports', label: 'Transaction Reports', icon: FileText, grant: 'Invoice.View' },
  { path: 'reports/builder', label: 'Report Builder', icon: FileText, grant: 'Reports.View' },
  { path: 'reports/audit', label: 'Company Audit Trail', icon: FileText, grant: 'Reports.View' },
  { path: 'portability', label: 'Data Portability', icon: Database, compliance: true, grant: 'Documents.Export', more: true },
  { path: 'continuity', label: 'Reporting Continuity', icon: ShieldCheck, compliance: true, grant: 'Reports.View', more: true },
  { path: 'preservation', label: 'Record Preservation', icon: ShieldCheck, compliance: true, grant: 'Reports.View', more: true },
  { path: 'regulatory-authorizations', label: 'Regulatory Authorizations', icon: ShieldCheck, compliance: true, grant: 'Regulatory.Evidence.View' },
  { path: 'delivery', label: 'Email & Templates', icon: Settings, grant: 'Company.Manage' },
  { path: 'taxpayer', label: 'Taxpayer Registration', icon: FileText, grant: 'Company.Manage', more: true },
  { path: 'rdo', label: 'Registered RDO', icon: FileText, grant: 'Company.View', more: true },
  { path: 'branches', label: 'Branches', icon: Building2, grant: 'Branch.View' },
  { path: 'team', label: 'Users & Access', icon: Users, grant: 'Users.Invite' },
  { path: 'roles', label: 'Roles and Permissions', icon: ShieldCheck, more: true },
  { path: 'profile', label: 'User Profile', icon: Settings },
  { path: 'security', label: 'Password and Security', icon: ShieldCheck },
]
const root = '/portal/client'
const workspaceKey = (id: string) => ['workspace', id]

const navigationGroups = [
  { id: 'sales', label: 'Sales', icon: FileText, paths: ['workstations', 'documents/SalesInvoice', 'documents/CreditMemo', 'documents/SalesOrder'] },
  { id: 'reports', label: 'Reports', icon: FileText, paths: ['reports', 'reports/builder', 'reports/audit'] },
  { id: 'connections', label: 'Integrations', icon: Settings, paths: [] as string[] },
  { id: 'compliance', label: 'BIR Compliance', icon: ShieldCheck, paths: [] as string[] },
  { id: 'billing', label: 'Credits & Billing', icon: Wallet, paths: [] as string[] },
  { id: 'settings', label: 'Settings', icon: Users, paths: ['company-setup', 'subscriber', 'company', 'documents/numbering', 'documents/delivery', 'delivery', 'taxpayer', 'rdo', 'branches', 'team', 'roles', 'profile', 'security'] },
]
type WorkspaceLink = typeof links[number]
const matchesSection = (path: string, section: string) => path === section || (!!path && section.startsWith(path + '/'))

function WorkspaceNavigation({ subscriber, grants, section, onNavigate, checkout }: {
  subscriber?: Subscriber; grants: string[]; section: string; onNavigate: () => void; checkout: boolean
}) {
  const [expanded, setExpanded] = useState<string>()
  const visible = links.filter(link => {
    if (link.path === '' || ['profile', 'security'].includes(link.path)) return true
    if (!subscriber || link.billing && subscriber.roleId !== 'owner') return false
    if (link.path === 'subscription' && !checkout) return false
    if (subscriber.billing === 'manual' && link.billing && link.path !== 'credits') return false
    if (subscriber.roleId === 'client-operator')
      return ['workstations', 'documents/SalesInvoice', 'documents/CreditMemo', 'documents/SalesOrder', 'reports', 'master-data'].includes(link.path) &&
        (!link.grant || grants.includes(link.grant))
    return (!link.grant || grants.includes(link.grant)) && (!link.fixture || subscriber.developmentFixture)
  })
  const groups = navigationGroups.map(group => ({
    ...group,
    entries: visible.filter(link => group.id === 'connections' ? link.integration
      : group.id === 'compliance' ? link.compliance
      : group.id === 'billing' ? link.billing : group.paths.includes(link.path)),
  })).filter(group => group.entries.length)
  const activeGroup = groups.find(group => group.entries.some(link => matchesSection(link.path, section)))?.id
  const open = expanded ?? activeGroup
  const renderLink = ({ path, label, icon: Icon }: WorkspaceLink) => <NavLink key={path} end={!path}
    to={root + (path ? '/' + path : '')} onClick={onNavigate}><Icon aria-hidden="true" size={16} />{label}</NavLink>

  return <nav aria-label="Client workspace" className="workspace-navigation">
    <div className="workspace-primary-links">{visible.filter(link => link.path === '').map(renderLink)}</div>
    {subscriber?.roleId === 'client-operator' && <div className="workspace-primary-links">
      {visible.filter(link => link.path === 'master-data').map(renderLink)}
    </div>}
    <div className="workspace-navigation-groups">{groups.map(({ id, label, icon: Icon, entries }) => <div key={id}>
      {id === 'connections' && visible.filter(link => link.path === 'master-data').map(renderLink)}
      {id === 'compliance' && visible.filter(link => link.path === 'reconciliation').map(renderLink)}
      <button type="button" className="workspace-nav-group" aria-expanded={open === id} aria-controls={'workspace-nav-' + id}
        onClick={() => setExpanded(open === id ? '' : id)}>
        <Icon aria-hidden="true" size={16} /><span>{label}</span><ChevronDown aria-hidden="true" size={15} />
      </button>
      <div className="workspace-nav-children" id={'workspace-nav-' + id} hidden={open !== id}>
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
      <h2>{demo ? 'Activate your Free Demo' : 'Test your ₱1 subscription payment'}</h2>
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

function CompanySelectors({ companies, selected, branches, setContext, busy }: {
  companies: CompanyList; selected: ActiveContext | null; branches: Branch[]; busy: boolean
  setContext: (company: string, branch?: string) => Promise<void>
}) {
  return <div className="workspace-company-picker">
    <Field id="company-selector" label="Company File"><Select id="company-selector" value={selected?.companyId ?? ''}
      disabled={busy || !companies.companies.length} onChange={event => void setContext(event.target.value)}>
      <option value="" disabled>Select a company file</option>
      {companies.companies.map(item => <option key={item.id} value={item.id}>{item.code} · {item.registeredName}</option>)}
    </Select></Field>
    {selected && <Field id="branch-selector" label="Branch"><Select id="branch-selector" disabled={busy} value={selected.branchId ?? ''}
      onChange={event => void setContext(selected.companyId, event.target.value)}>
      <option value="">All company branches</option>
      {branches.map(branch => <option value={branch.id} key={branch.id}>{branch.code} · {branch.name}</option>)}
    </Select></Field>}
  </div>
}

function Overview({ details, subscriber, branches, active, canSetup }: { details: CompanyDetails; subscriber: Subscriber; branches: Branch[]; active: ActiveContext; canSetup: boolean }) {
  const rdo = details.assignments.find(item => !item.branchId && !item.effectiveUntil)
  return <Card className="workspace-card">
    <h2>{details.company.registeredName}</h2>
    {canSetup && <Link className="text-link" to={root + '/company-setup'}>Open company setup</Link>}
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

function SubscriberWorkspace({ subscriber, user, active, section, startSetup }: {
  subscriber: Subscriber; user: Session; active: ActiveContext | null; section: string; startSetup: (companyId: string) => Promise<void>
}) {
  const queryClient = useQueryClient()
  const base = '/workspace/' + subscriber.id
  const companyPath = base + '/companies/' + active?.companyId
  const catalog = useQuery({ ...catalogQuery, enabled: section === 'subscriber' })
  const query = useQuery({ queryKey: ['companies', base], queryFn: () => api<CompanyList>(base + '/companies') })
  const details = useQuery({ queryKey: ['company', companyPath], queryFn: () => api<CompanyDetails>(companyPath), enabled: !!active })
  const branches = useQuery({ queryKey: ['branches', companyPath], queryFn: () => api<Branch[]>(companyPath + '/branches'), enabled: !!active })
  const rdos = useQuery({ queryKey: ['rdos', base], queryFn: () => api<RdoReference[]>(base + '/rdos'),
    enabled: ['taxpayer', 'branches'].includes(section) })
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
  if (section === 'onboarding') return <Card className="workspace-card"><h2>Company setup</h2>
    <p>Contact your EMBM eFiscal administrator to have a company file provisioned for your account.</p></Card>
  let content
  if (section === 'subscriber') {
    return subscriber.roleId === 'owner'
      ? <SettingsForm title="Subscriber Information" action="Save subscriber information" submit={async form => {
          await api(base, 'PUT', { name: form.get('name') })
          await queryClient.invalidateQueries({ queryKey: workspaceKey(user.id) })
        }}>
          <Field id="subscriber-name" label="Subscriber Name"><Input id="subscriber-name" name="name" defaultValue={subscriber.name} maxLength={150} required /></Field>
          <p>Account status · {subscriber.status}{catalog.data?.checkoutAvailable && subscriber.billing !== 'manual' &&
            (' · ' + (catalog.data.plans.find(plan => plan.id === subscriber.planId)?.name ?? subscriber.planId))}</p>
        </SettingsForm>
      : <Card className="workspace-card"><h2>{subscriber.name}</h2><p>Subscriber status · {subscriber.status}</p></Card>
  }
  if (section === 'roles') {
    content = <Card className="workspace-card"><h2>Roles and Permissions</h2><p>Assigned role · {subscriber.roleId}</p>
      <ul className="grants-grid">{grants.map(grant => <li key={grant}>{grant}</li>)}</ul>
    </Card>
  } else if (section === 'team') {
    const selected = companies.companies.find(company => company.id === active?.companyId)
    content = grants.includes('Users.Invite') ? <TeamSettings path={base + '/team'} companies={companies.companies}
      companyTeam={selected ? { path: companyPath + '/team', name: selected.registeredName } : undefined} />
      : <ErrorState>Team management is unavailable for your role.</ErrorState>
  } else if (!active) {
    content = <Card className="workspace-card"><h2>{companies.companies.length ? 'Choose a company file' : 'Waiting for company setup'}</h2>
      <p>{companies.companies.length ? 'Select a Company File in the sidebar.' : 'Your EMBM eFiscal administrator sets up your company file.'}</p>
      {canEdit && companies.companies.length === 1 && <Button type="button" onClick={() => void startSetup(companies.companies[0].id)}>
        Start company setup
      </Button>}</Card>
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
    else if (section === 'workstations' || section === 'documents' || section.startsWith('documents/'))
      content = <DocumentsWorkspace key={companyPath} base={companyPath + '/documents'} companyPath={companyPath} section={section} branch={active.branchId ?? undefined} grants={grants} active={subscriber.status === 'Active'} />
    else if (section === 'regulatory-authorizations') content = grants.includes('Regulatory.Evidence.View')
      ? <RegulatoryAuthorizationWorkspace key={companyPath} base={companyPath + '/regulatory-authorizations'} branches={branches.data ?? []} />
      : <ErrorState>Authorization evidence is unavailable for your role.</ErrorState>
    else if (section === 'portability') content = <TaxpayerPortability key={companyPath} base={companyPath + '/portability'} />
    else if (section === 'continuity') content = <ReportingContinuity key={companyPath} base={companyPath + '/continuity'} branches={branches.data ?? []} />
    else if (section === 'preservation') content = <TaxpayerPreservation key={companyPath} base={companyPath + '/preservation'} branches={branches.data ?? []} />
    else if (section === 'reporting') content = grants.includes('Reports.View')
      ? <ReportingWorkspace key={companyPath} base={companyPath + '/reporting'} /> : <ErrorState>Reporting access is unavailable for your role.</ErrorState>
    else if (section === 'reports/audit') content = grants.includes('Reports.View')
      ? <CompanyAudit key={companyPath} base={companyPath} grants={grants} /> : <ErrorState>Reporting access is unavailable for your role.</ErrorState>
    else if (section === 'reports/builder') content = grants.includes('Reports.View') && grants.includes('Invoice.View')
      ? <ReportBuilder key={companyPath} base={companyPath} branch={active.branchId ?? undefined} grants={grants} />
      : <ErrorState>Report Builder is unavailable for your role.</ErrorState>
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
    else if (section === 'integrations/bir') content = canEdit
      ? <CompanyBirIntegration key={companyPath} base={companyPath + '/reporting'} />
      : <ErrorState>Managing reporting settings requires Company.Manage permission.</ErrorState>
    else if (section === 'integrations' || section.startsWith('integrations/'))
      content = <ConnectWorkspace key={companyPath} base={companyPath + '/connect'} master={companyPath + '/master-data'}
        section={section} branches={branches.data ?? []} branch={active.branchId ?? undefined} />
    else if (section === 'company-setup') content = canEdit
      ? <CompanySetup key={companyPath} base={companyPath} details={details.data} grants={grants} branch={active.branchId ?? undefined} />
      : <ErrorState>Company setup requires Company.Manage permission.</ErrorState>
    else if (section === 'company' && canEdit) content = <CompanySettings key={companyPath} {...config} />
    else if (section === 'taxpayer' && canEdit) content = <TaxpayerSettings key={companyPath} {...config} rdos={rdos.data ?? []} />
    else if (section === 'rdo') content = <RdoHistory details={details.data} />
    else if (section === 'branches') content = <BranchSettings key={companyPath} {...config} branches={branches.data} rdos={rdos.data ?? []} editable={grants.includes('Branch.Manage')} />
    else if (section === 'company' || section === 'taxpayer') content = <ErrorState>Editing these settings requires Company.Manage permission.</ErrorState>
    else content = <div className="workspace-stack">
      <CompanyDashboard key={companyPath} base={companyPath} branch={active.branchId ?? undefined} />
      <Overview details={details.data} subscriber={subscriber} branches={branches.data} active={active} canSetup={canEdit} />
    </div>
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
  const [selected, setSelected] = useState('')
  const [showNavigation, setNavigationVisible] = useState(() => !window.matchMedia('(max-width: 760px)').matches)
  const [error, setError] = useState('')
  const activeSubscribers = query.data?.subscribers.filter(subscriber => subscriber.status !== 'PendingPayment') ?? []
  const subscriber = activeSubscribers.find(item => item.id === selected) ??
    activeSubscribers.find(item => item.id === query.data?.active?.subscriberId) ?? activeSubscribers[0]

  const active = query.data?.active?.subscriberId === subscriber?.id ? query.data?.active ?? null : null
  const subscriberPath = '/workspace/' + subscriber?.id
  const companyPath = subscriberPath + '/companies/' + active?.companyId
  const companies = useQuery({ queryKey: ['companies', subscriberPath], queryFn: () => api<CompanyList>(subscriberPath + '/companies'), enabled: !!subscriber })
  const branches = useQuery({ queryKey: ['branches', companyPath], queryFn: () => api<Branch[]>(companyPath + '/branches'), enabled: !!active })
  const company = companies.data?.companies.find(item => item.id === active?.companyId)
  const guidesSetup = subscriber?.roleId === 'company-admin' || subscriber?.roleId === 'owner' && subscriber.billing === 'manual'
  const adminLanding = section === '' && guidesSetup && !!active &&
    !!companies.data?.permissions.includes('Company.Manage')
  const senderBase = companyPath + '/configuration'
  const sender = useQuery({ queryKey: ['company-sender', senderBase], queryFn: () => api<SenderData>(senderBase + '/sender'),
    enabled: adminLanding, retry: false })
  const [switching, setSwitching] = useState(false)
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

  async function setContext(companyId: string, branchId?: string) {
    if (!mayChangeDocumentContext()) return false
    setSwitching(true)
    setError('')
    try {
      await api(subscriberPath + '/context', 'POST', { companyId, branchId: branchId || null })
      await queryClient.invalidateQueries({ queryKey: workspaceKey(user.id) })
      return true
    } catch (failure) { setError(errorMessage(failure)); return false }
    finally { setSwitching(false) }
  }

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

  if (adminLanding && sender.isSuccess && !sender.data.profile)
    return <Navigate replace to={root + '/company-setup'} />
  return <main className={'portal client-workspace' + (showNavigation ? '' : ' workspace-nav-collapsed')} id="main-content">
    <header className="portal-header"><div className="workspace-header-context">
      <Button variant="light" type="button" aria-expanded={showNavigation} aria-controls="client-navigation"
        onClick={() => setNavigationVisible(!showNavigation)}>{showNavigation ? 'Hide navigation' : 'Show navigation'}</Button>
      {!showNavigation && subscriber && <span className="workspace-context-name">{company?.registeredName ?? 'Select a company in navigation'}</span>}
      {subscriber?.developmentFixture && <Badge tone="warning">Development subscriber</Badge>}</div>
      <div className="workspace-header-actions">
        <WorkspaceAppearance key={user.id} userId={user.id} />
        {subscriber?.status === 'Active' && active && companies.data?.permissions.some(grant => ['Invoice.SaveAndSend', 'CreditMemo.SaveAndSend', 'SalesOrder.Save'].includes(grant)) && !creating && section !== 'workstations' && <Button asChild><Link to={root + '/workstations'}><Plus aria-hidden="true" size={16} /> New transaction</Link></Button>}
        <Button variant="light" type="button" onClick={() => void logout()}><LogOut aria-hidden="true" size={16} /> Sign Out</Button>
      </div></header>
    <aside id="client-navigation" className="portal-sidebar" hidden={!showNavigation}>
      <Brand />
      {companies.data && <CompanySelectors companies={companies.data} selected={active} branches={branches.data ?? []}
        setContext={async (companyId, branchId) => {
          const firstCompany = !active && guidesSetup && section === ''
          if (await setContext(companyId, branchId) && firstCompany) navigate(root + '/company-setup')
        }} busy={switching} />}
      <WorkspaceNavigation key={section} subscriber={subscriber} grants={companies.data?.permissions ?? []} section={section} checkout={checkout}
        onNavigate={() => { if (window.matchMedia('(max-width: 760px)').matches) setNavigationVisible(false) }} />
    </aside>
    <div className="portal-main">
      <div className="portal-content workspace-stack">
        {(!creating || !query.data?.active) && <h1>{checkoutId && checkout ? 'Checkout' : section === 'workstations' ? 'New transaction' : section
          ? links.find(link => matchesSection(link.path, section))?.label ?? 'Company setup' : 'Welcome, ' + user.fullName}</h1>}
        {error && <ErrorState>{error}</ErrorState>}
        {activeSubscribers.length > 1 && <Field id="subscriber-selector" label="Subscriber"><Select id="subscriber-selector" value={subscriber?.id ?? ''}
          onChange={event => { if (mayChangeDocumentContext()) setSelected(event.target.value) }}>{activeSubscribers.map(item => <option key={item.id} value={item.id}>{item.name}</option>)}</Select></Field>}
        {checkoutId && checkout ? <HostedCheckout key={checkoutId} id={checkoutId} /> : section === 'profile' ? <UserSettings user={user} refresh={async () => { await queryClient.invalidateQueries({ queryKey: sessionQuery.queryKey }) }} />
          : section === 'security' ? <SecuritySettings signedOut={signedOut} />
          : query.isPending ? <LoadingState label="Loading subscriber status…" />
          : query.isError ? <ErrorState>{errorMessage(query.error)}</ErrorState>
          : subscriber ? <SubscriberWorkspace key={subscriber.id} subscriber={subscriber} user={user} section={section}
            active={active} startSetup={async companyId => { if (await setContext(companyId)) navigate(root + '/company-setup') }} />
          : query.data.pending ? <PendingPayment pending={query.data.pending} />
          : <Card className="workspace-card"><h2>Subscriber access unavailable</h2>
            <p>{query.data.subscribers.length ? 'Your subscriber access is not active.' : 'You can join a subscriber using an invitation from its Account Owner.'}</p></Card>}
      </div>
    </div>
  </main>
}

export function ClientWorkspace() {
  const session = useQuery(sessionQuery)
  if (session.isPending || (session.isFetching && !session.isFetchedAfterMount)) return <main id="main-content" className="container section"><LoadingState label="Checking session…" /></main>
  if (session.isError) return <main id="main-content" className="container section"><ErrorState>{errorMessage(session.error)}</ErrorState>
    <Button variant="light" onClick={() => void session.refetch()}>Try again</Button></main>
  return session.data?.kind === 'Customer' ? <WorkspaceShell key={session.data.id} user={session.data} /> : <Navigate to="/sign-in" replace />
}
