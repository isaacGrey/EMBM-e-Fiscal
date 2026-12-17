import { useState, type FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowLeft, LockKeyhole, ShieldCheck } from 'lucide-react'
import { Link, useNavigate } from 'react-router-dom'
import { Brand } from '@/components/brand'
import { Button, Card, EmptyState, ErrorState, Field, Input, Select } from '@/components/ui'
import { birApi, errorMessage, type RdoReference } from '@/lib/account-api'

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

export function BirAccessUnavailable() {
  return <main className="access-page access-bir" id="main-content">
    <div className="access-wrap sign-in-wrap">
      <Brand /><BackHome />
      <Card className="sign-in-card">
        <h1>BIR Read-Only Portal</h1>
        <EmptyState title="Access unavailable">Regulator access requires formal authorization.</EmptyState>
        <Button asChild><Link to="/bir/sign-in">Sign In</Link></Button>
      </Card>
    </div>
  </main>
}
