import { useEffect, useState, type ReactNode } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import {
  Activity, ArrowUpRight, Building2, Inbox, LayoutDashboard, LogOut, Plug, Settings2, ShieldCheck, SlidersHorizontal, Users, Wallet,
} from 'lucide-react'
import { Link, Navigate, NavLink, useLocation, useNavigate, useSearchParams } from 'react-router-dom'
import { Brand } from '@/components/brand'
import { PageLoading } from '@/components/page-loading'
import { Badge, Button, Card, ErrorState, LoadingState } from '@/components/ui'
import { api, errorMessage, sessionQuery, type Session } from '@/lib/account-api'
import { WorkspaceAppearance } from '@/components/workspace-appearance'
import { catalogQuery } from '@/lib/subscriptions'
import { AccountShell } from './identity'
import { VendorAccess } from './vendor-access'
import { VendorAccreditationWorkspace } from './vendor-accreditation'
import { VendorBilling, VendorCreditManagement } from './vendor-billing'
import { VendorBirConnector } from './vendor-bir-connector'
import { VendorConnect } from './vendor-connect'
import { VendorFiscalDefaults } from './vendor-fiscal-defaults'
import { VendorInvoicePermit } from './vendor-invoice-permit'
import { Numbering } from './documents'
import { VendorBirAccess, VendorDirectory, VendorOverview } from './vendor-monitoring'
import { StartVendorOnboarding, VendorCompanyDetails, VendorOnboarding } from './vendor-onboarding'
import { VendorConnectionRequests } from './vendor-connection-requests'
import { VendorOfficialEmail } from './vendor-official-email'
import { VendorRegulatorySchemas } from './vendor-regulatory-schemas'
import { VendorTaxpayerReview } from './vendor-taxpayer-review'
import { VendorIntegrationRequests } from './vendor-integration-requests'
import './workspace.css'
import './vendor-workspace.css'

const root = '/portal/admin'
const navigation = [
  ['Operations', [
    ['', 'Dashboard', LayoutDashboard],
    ['connection-requests', 'Connection Requests', Inbox],
    ['integration-requests', 'Integration Requests', Plug],
    ['companies', 'Companies', Building2],
    ['client-users', 'Client User Access', Users],
    ['subscribers', 'Client Accounts', Users],
    ['credits', 'Client Credits', Wallet],
  ]],
  ['Platform', [
    ['connectors', 'API Integrations', Plug],
    ['bir-access', 'BIR Access Management', ShieldCheck],
    ['fiscal-defaults', 'Fiscal Defaults', SlidersHorizontal],
    ['system', 'System Monitoring', Activity],
    ['security', 'Security & Audit', ShieldCheck],
    ['platform', 'Platform Administration', Settings2],
  ]],
] as const

export function VendorWorkspace() {
  const user = useQuery(sessionQuery)
  if (user.isPending || (user.isFetching && !user.isFetchedAfterMount)) return <PageLoading label="Checking your session…" />
  if (user.isError) return <AccountShell title="Super Admin workspace" description=""><ErrorState>{errorMessage(user.error)}</ErrorState></AccountShell>
  if (user.data?.kind !== 'Vendor') return <AccountShell title="Super Admin workspace" description="Sign in with your administrator account.">
    <Link className="text-link section-link" to="/admin/sign-in">Sign In</Link>
  </AccountShell>
  return <VendorConsole user={user.data} />
}

function VendorConsole({ user }: { user: Session }) {
  const [error, setError] = useState('')
  const [signingOut, setSigningOut] = useState(false)
  const cache = useQueryClient()
  const navigate = useNavigate()
  const [params] = useSearchParams()
  const catalog = useQuery(catalogQuery)
  const checkout = catalog.data?.checkoutAvailable === true
  const subpath = useLocation().pathname.slice(root.length + 1)
  const [section = ''] = subpath.split('/')
  useEffect(() => {
    if (subpath && !navigation.some(([, entries]) => entries.some(([path]) => path === section)) &&
        !['official-email', 'access', 'accreditation', 'bir-connector', 'taxpayer-review', 'regulatory-schemas', 'subscriptions'].includes(section)) return
    void api('/vendor/monitoring/navigation', 'POST', { section: subpath || 'dashboard' }).catch(() => {})
  }, [section, subpath])
  const has = (permission: string) => user.vendor?.permissions.includes(permission) ?? false
  const canOnboard = has('Companies.OnboardClients')
  const canManageEmail = has('Platform.ManageOfficialEmail')
  const canConnect = has('Connectors.View')
  const canAssignBir = !!user.vendor?.regulatorAccessEnabled && has('Regulator.ManageDevelopmentAccess')
  const canReview = has('Vendor.Regulatory.Assign') || has('Vendor.Regulatory.ReviewAssigned')
  const canReviewAccreditation = !!user.vendor?.development && has('Accreditation.View')
  const tools = [
    { section: 'platform', title: 'Platform settings', allowed: checkout },
    { section: 'official-email', title: 'Official Email', allowed: canManageEmail },
    { section: 'access', title: 'Access management', allowed: !!user.vendor?.development && has('Access.ManageDevelopmentUsers') },
    { section: 'connectors', title: 'Universal API Connector Builder', allowed: canConnect },
    { section: 'accreditation', title: 'Regulatory Compliance', allowed: canReviewAccreditation },
    { section: 'bir-connector', title: 'BIR API Configuration', allowed: has('Vendor.BirConnector.View') },
    { section: 'taxpayer-review', title: 'Taxpayer Verification', allowed: canReview },
    { section: 'regulatory-schemas', title: 'Regulatory Schema Registry', allowed: canReviewAccreditation },
  ]
  const integrationLinks = [
    ['connectors', 'Connector registry'],
    ['connectors/api-sandbox', 'API sandbox'],
    ['connectors/mapping-templates', 'Mapping templates'],
    ['connectors/monitor', 'Connector monitoring'],
  ]
  const title = navigation.flatMap(([, entries]) => [...entries]).find(([path]) => section === path)?.[1]
    ?? tools.find(tool => section === tool.section)?.title ?? 'Super Admin workspace'
  const platformTools = tools.filter(tool => tool.allowed && tool.section !== 'connectors')
  const platformLanding = platformTools[0]?.section
  const platform = tools.some(tool => tool.section === section && section !== 'connectors')
  const allowed = (path: string) => {
    if (path === 'client-users' || path === 'connection-requests' || path === 'integration-requests') return canOnboard
    if (path === 'connectors') return canConnect
    if (path === 'bir-access') return canAssignBir
    if (path === 'fiscal-defaults') return has('FiscalDefaults.Manage')
    if (path === 'platform') return !!platformLanding
    return true
  }

  async function signOut() {
    setSigningOut(true)
    setError('')
    try {
      await api('/auth/logout', 'POST')
      cache.clear()
      cache.setQueryData(sessionQuery.queryKey, null)
      navigate('/admin/sign-in', { replace: true })
    } catch (failure) { setError(errorMessage(failure)); setSigningOut(false) }
  }

  let content
  switch (section) {
    case '':
      content = <VendorOverview section="overview" canOnboard={canOnboard} canConnect={canConnect} canAssignBir={canAssignBir} />
      break
    case 'connection-requests':
      content = canOnboard ? <VendorConnectionRequests canManageEmail={canManageEmail} /> : <ErrorState>Company onboarding permission is required.</ErrorState>
      break
    case 'integration-requests':
      content = canOnboard ? <VendorIntegrationRequests /> : <ErrorState>Company onboarding permission is required.</ErrorState>
      break
    case 'companies':
      if (params.has('create') || params.has('details')) {
        const subscriber = params.get('subscriber') ?? ''
        const company = params.get('details') ?? ''
        content = canOnboard ? params.has('create') ? <StartVendorOnboarding /> :
          <VendorCompanyDetails key={subscriber + company} subscriber={subscriber} company={company}
            canManageCredits={has('Billing.ManagePlatform')} /> : <ErrorState>Company onboarding permission is required.</ErrorState>
        break
      }
      if (params.has('numbering')) {
        const subscriber = params.get('subscriber') ?? ''
        const company = params.get('numbering') ?? ''
        const base = '/vendor/onboarding/' + encodeURIComponent(subscriber) + '/companies/' + encodeURIComponent(company) + '/documents'
        content = canOnboard ? <>
          <Link className="text-link" to={root + '/companies'}>Back to Companies</Link>
          <Numbering key={base} base={base} initialBranch="" initialDate="" canPublish />
        </> : <ErrorState>Company onboarding permission is required.</ErrorState>
        break
      }
      if (params.has('invoicePermit')) {
        content = canOnboard ? <VendorInvoicePermit /> : <ErrorState>Company onboarding permission is required.</ErrorState>
        break
      }
      content = <>
        {canOnboard && <VendorOnboarding canReview={canReview} canAssignBir={canAssignBir} canManageCredits={has('Billing.ManagePlatform')} />}
        <VendorDirectory key="companies" type="companies" canAssignBir={canAssignBir} canOnboard={canOnboard} />
      </>
      break
    case 'client-users':
      content = canOnboard ? params.has('subscriber') && params.has('company')
        ? <VendorOnboarding invitationsOnly />
        : <><VendorDirectory type="companies" canOnboard canAssignBir={canAssignBir} accessOnly />
          <VendorOnboarding invitationsOnly /></>
        : <ErrorState>Company onboarding permission is required.</ErrorState>
      break
    case 'subscribers': case 'security':
      content = <VendorDirectory key={section} type={section} />
      break
    case 'subscriptions':
      content = checkout ? <VendorBilling monitoring /> : <Card className="workspace-card">
        <Link className="text-link" to={root + '/credits'}>Open Client Credits</Link>
      </Card>
      break
    case 'platform':
      if (!checkout && !catalog.isPending)
        return <Navigate to={platformLanding ? root + '/' + platformLanding : root} replace />
      content = checkout ? <VendorBilling canManage={has('Billing.ManagePlatform')} /> : <LoadingState />
      break
    case 'credits':
      content = has('Billing.ManagePlatform') ? <VendorCreditManagement /> : <VendorOverview section="credits" />
      break
    case 'system':
      content = <VendorOverview section={section} canConnect={canConnect} />
      break
    case 'bir-access':
      content = canAssignBir ? <VendorBirAccess /> : <ErrorState>Development regulator access is unavailable for this session.</ErrorState>
      break
    case 'connectors':
      content = canConnect ? <VendorConnect /> : <ErrorState>Connector view permission is required.</ErrorState>
      break
    case 'fiscal-defaults':
      content = allowed(section) ? <VendorFiscalDefaults /> : <ErrorState>Fiscal defaults permission is required.</ErrorState>
      break
    default: {
      const pages: Record<string, ReactNode> = {
        access: <VendorAccess />, accreditation: <VendorAccreditationWorkspace />, 'official-email': <VendorOfficialEmail />,
        'bir-connector': <VendorBirConnector />, 'taxpayer-review': <VendorTaxpayerReview />,
        'regulatory-schemas': <VendorRegulatorySchemas />,
      }
      content = tools.some(tool => tool.section === section && tool.allowed) ? pages[section] : <ErrorState>This workspace is unavailable for your role.</ErrorState>
    }
  }

  return <main className="vendor-console" id="main-content">
    <header className="vendor-console-bar">
      <Brand />
      <div className="vendor-console-account"><span>{user.fullName}</span>
        {user.vendor?.development && <Badge>Development</Badge>}
        <WorkspaceAppearance key={user.id} userId={user.id} />
        <Button type="button" variant="light" disabled={signingOut} onClick={() => void signOut()}><LogOut size={16} /> Sign Out</Button>
      </div>
    </header>
    <div className="vendor-console-body">
      <nav className="vendor-console-nav" aria-label="Super Admin workspaces">
        {navigation.map(([group, entries]) => <div className="vendor-nav-group" key={group}>
          <p>{group}</p>
          {entries.filter(([path]) => allowed(path)).map(([path, label, Icon]) =>
            <NavLink key={path} to={path ? root + '/' + (path === 'platform' ? platformLanding : path) : root} end={path !== 'connectors'}
              className={path === 'platform' && platform ? 'vendor-nav-selected' : undefined}>
              <Icon aria-hidden="true" size={17} /><span>{label}</span>
            </NavLink>)}
        </div>)}
      </nav>
      <section className="vendor-console-content" aria-labelledby="vendor-page-title">
        <div className="vendor-page-heading">
          <h1 id="vendor-page-title">{title}</h1>
          {!section && canOnboard && <Button asChild><Link to={root + '/connection-requests'}>Review connection requests <ArrowUpRight size={16} /></Link></Button>}
        </div>
        {error && <ErrorState>{error}</ErrorState>}
        {platform && (platformTools.length > 1 || canConnect) && <nav aria-label="Platform administration tools" className="vendor-subnav">
          {tools.filter(tool => tool.allowed).map(tool =>
            <NavLink end key={tool.section} to={root + '/' + tool.section}>{tool.title}</NavLink>)}
        </nav>}
        {section === 'connectors' && canConnect && <nav aria-label="Integration tools" className="vendor-subnav">
          {integrationLinks.map(([path, label]) => <NavLink end key={path} to={root + '/' + path}>{label}</NavLink>)}
        </nav>}
        <div className="vendor-page-body">{content}</div>
      </section>
    </div>
  </main>
}
