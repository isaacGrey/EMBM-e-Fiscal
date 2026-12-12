import { useState, type FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Badge, Button, Card, ErrorState, Field, Input, LoadingState } from '@/components/ui'
import { api, errorMessage } from '@/lib/account-api'

type OfficialEmail = { email: string | null; revision: number; notificationReady: boolean; development: boolean }
const path = '/vendor/official-email'
const queryKey = ['vendor-official-email']

export function VendorOfficialEmail() {
  const query = useQuery({ queryKey, queryFn: () => api<OfficialEmail>(path), retry: false })
  if (query.isPending) return <LoadingState />
  if (query.isError) return <ErrorState>{errorMessage(query.error)}</ErrorState>
  return <OfficialEmailForm settings={query.data} />
}

function OfficialEmailForm({ settings }: { settings: OfficialEmail }) {
  const cache = useQueryClient()
  const [draft, setDraft] = useState<{ email: string; revision: number }>()
  const [error, setError] = useState('')
  const [status, setStatus] = useState('')
  const [busy, setBusy] = useState(false)
  const value = draft?.email ?? settings.email ?? ''
  const changed = value.trim() !== (settings.email ?? '')

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setBusy(true); setStatus(''); setError('')
    try {
      const saved = await api<OfficialEmail>(path, 'PUT', { email: value, expectedRevision: draft?.revision ?? settings.revision })
      cache.setQueryData(queryKey, saved)
      void cache.invalidateQueries({ queryKey: ['connection-requests'] })
      setDraft(undefined)
      setStatus('Official email saved.')
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }

  async function sendTest() {
    setBusy(true); setStatus(''); setError('')
    try {
      const { reference } = await api<{ reference: string }>(path + '/test', 'POST')
      setStatus((settings.development ? 'Test written to the local mailbox.' : 'Test accepted by the mail relay.') + ' Reference ' + reference)
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }

  return <Card className="workspace-card">
    <div className="access-actions">
      <h2>eFiscal company email</h2>
      <Badge tone={settings.notificationReady ? 'success' : 'warning'}>
        {settings.notificationReady ? settings.development ? 'Local test delivery' : 'Notifications enabled' : 'Delivery pending'}
      </Badge>
    </div>
    <p>Connection request notifications go to this mailbox. Use it to reply to prospective clients from your email app.</p>
    <form className="workspace-form" onSubmit={event => void save(event)}>
      <Field id="official-efiscal-email" label="Official email address">
        <Input id="official-efiscal-email" type="email" value={value} maxLength={254} required disabled={busy}
          onChange={event => { setDraft({ email: event.target.value, revision: draft?.revision ?? settings.revision }); setStatus(''); setError('') }} />
      </Field>
      <div className="access-actions">
        <Button type="submit" disabled={busy || !changed}>Save official email</Button>
        <Button type="button" variant="light" onClick={() => void sendTest()}
          disabled={busy || changed || !settings.notificationReady}>Send test email</Button>
      </div>
    </form>
    {settings.development ? <p>Use a synthetic <code>.test</code> address to test delivery on this computer.</p>
      : !settings.notificationReady && <p>Notifications require an approved recipient and mail relay on the server.</p>}
    {status && <p role="status">{status}</p>}
    {error && <ErrorState>{error}</ErrorState>}
  </Card>
}
