import { useState, type FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowLeft, ArrowRight, Building2, FileText, LayoutDashboard, LockKeyhole, Settings, ShieldCheck, Users, Wallet } from 'lucide-react'
import { Link, useNavigate } from 'react-router-dom'
import { Brand } from '@/components/brand'
import { Badge, Button, Card, Dialog, DialogContent, DialogTrigger, EmptyState, ErrorState, Field, Input, LoadingState, Select } from '@/components/ui'
import { WorkspacePreview } from '@/components/workspace-preview'
import { birApi, errorMessage, type RdoReference } from '@/lib/account-api'
import { healthQuery } from '@/lib/platform'

export const portals = {
  client: { title: 'Client Business Portal', signIn: '/sign-in', url: '/preview/client', icon: Building2,
    sections: [[LayoutDashboard, 'Overview'], [FileText, 'Documents'], [Wallet, 'Credit Usage History'], [Settings, 'Company settings']] },
  vendor: { title: 'Vendor Super Admin Portal', signIn: '/vendor/sign-in', url: '/portal/vendor', icon: Settings,
    sections: [[LayoutDashboard, 'Overview'], [Building2, 'Subscribers'], [Wallet, 'Subscriptions'], [Users, 'Permissions']] },
  bir: { title: 'BIR Read-Only Portal', signIn: '/bir/sign-in', url: '/portal/bir', icon: ShieldCheck,
    sections: [[LayoutDashboard, 'Overview'], [FileText, 'Document search'], [Building2, 'Registered RDOs']] },
} as const
type Role = keyof typeof portals

function BackHome() {
  return <Link className="back-link" to="/"><ArrowLeft size={16} /> Back to EMBM EFiscal</Link>
}

export const birAvailability = {
  queryKey: ['local-bir-availability'], queryFn: () => birApi<{ enabled: boolean }>('/auth/bir/availability'), retry: false,
} as const

export function BirSignIn() {
  const enabled = useQuery(birAvailability).data?.enabled === true
  const rdos = useQuery({ queryKey: ['bir-rdos'],
    queryFn: () => birApi<RdoReference[]>('/connection-requests/rdos'), enabled, retry: false })
  const canSignIn = enabled && !!rdos.data?.length
  const navigate = useNavigate()
  const cache = useQueryClient()
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  async function signIn(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (!canSignIn) return
    const form = new FormData(event.currentTarget)
    const rdo = form.get('rdo')
    if (!rdos.data?.some(office => office.code === rdo)) return
    setBusy(true)
    setError('')
    try {
      await birApi('/auth/bir/login', 'POST', { email: form.get('email'), password: form.get('password') })
      cache.clear()
      navigate('/portal/bir', { replace: true, state: { rdo } })
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }
  return <main className="access-page access-bir" id="main-content">
    <div className="access-wrap sign-in-wrap">
      <Brand /><BackHome />
      <Card className="sign-in-card">
        <span className="icon-tile"><ShieldCheck size={23} /></span>
        <h1>BIR Read-Only Portal</h1>
        <p>{enabled ? 'Sign in with a synthetic regulator account.' : 'Regulator access requires formal authorization. Sign-in is disabled.'}</p>
        <form onSubmit={event => void signIn(event)}><fieldset disabled={busy}>
          <Field id="bir-user" label={enabled ? 'Synthetic regulator email' : 'Authorized government email or user ID'}>
            <Input id="bir-user" name="email" type="email" disabled={!enabled} autoComplete="username" required maxLength={254} />
          </Field>
          <Field id="bir-password" label="Password"><Input id="bir-password" name="password" disabled={!enabled} type="password" autoComplete="current-password" required maxLength={128} /></Field>
          <Field id="bir-rdo" label="Revenue District Office (RDO)">
            <Select id="bir-rdo" name="rdo" defaultValue="" disabled={!canSignIn} required>
              <option value="" disabled>Choose an RDO</option>
              {rdos.data?.map(office => <option key={office.code} value={office.code}>{office.code}{' \u00B7 '}{office.name}</option>)}
            </Select>
          </Field>
          {enabled && rdos.isError && <ErrorState>{errorMessage(rdos.error)}</ErrorState>}
          {enabled && rdos.data?.length === 0 && <ErrorState>No active RDOs are configured.</ErrorState>}
          {error && <ErrorState>{error}</ErrorState>}
          <Button type="submit" disabled={!canSignIn}>{busy ? 'Signing in…' : 'Sign In'} <LockKeyhole size={15} /></Button>
        </fieldset></form>
        <p className="access-footnote">{enabled
          ? 'This demo uses synthetic records. The selected RDO filters the companies already assigned to your account.'
          : 'An RDO request never grants access. An authorized identity provider will enforce regulator permissions and multi-factor authentication.'}</p>
      </Card>
    </div>
  </main>
}

function ApiStatus() {
  const { isPending, isError, isFetching, refetch } = useQuery(healthQuery)
  if (isPending) return <LoadingState label="Checking local API health" />
  if (isError) return <div><ErrorState>Local API unavailable.</ErrorState><Button disabled={isFetching} variant="light" onClick={() => void refetch()}>{isFetching ? 'Checking…' : 'Try again'}</Button></div>
  return <Badge tone="success">Local API healthy</Badge>
}

export function PortalLayout({ role }: { role: Role }) {
  const portal = portals[role]
  return <main className={'portal portal-' + role} id="main-content">
    <aside className="portal-sidebar">
      <Brand /><p>{portal.title}</p>
      <nav aria-label={portal.title}>
        {portal.sections.map(([Icon, label], index) => index === 0
          ? <Link to={portal.url} key={label} aria-current="page"><Icon size={17} />{label}</Link>
          : <span key={label} aria-disabled="true"><Icon size={17} />{label}</span>)}
      </nav>
    </aside>
    <div className="portal-main">
      <header className="portal-header"><Badge>Development preview</Badge><Button variant="light" asChild><Link to={portal.signIn}>Sign In</Link></Button></header>
      <div className="portal-content">
        <h1>{portal.title}</h1>
        {role === 'client' ? <>
          <p>Explore a sample e-Invoicing workspace. Live invoice issuance and company records are currently unavailable.</p>
          <div className="portal-status"><ApiStatus /><Dialog>
            <DialogTrigger asChild><Button variant="light">About this preview</Button></DialogTrigger>
            <DialogContent title="About this preview" description="The dashboard uses sample records. The API badge checks the local service’s health.">
              <p>Production accounts, payments, documents, and government submissions are unavailable here.</p>
            </DialogContent>
          </Dialog></div>
          <WorkspacePreview />
        </> : <Card><EmptyState title="Access unavailable">{role === 'bir'
          ? 'Regulator access requires formal authorization. The portal is read-only and records will be restricted by grants.'
          : 'Administrative access requires an authenticated vendor account.'}</EmptyState></Card>}
      </div>
    </div>
  </main>
}
