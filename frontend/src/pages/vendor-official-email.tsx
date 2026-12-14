import { useState, type FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Badge, Button, Card, ErrorState, Field, Input, LoadingState } from '@/components/ui'
import { api, errorMessage } from '@/lib/account-api'

type OfficialEmail = {
  email: string | null; revision: number; notificationReady: boolean; development: boolean
  smtpHost: string | null; smtpPort: number; smtpSender: string | null
  smtpUsername: string | null; smtpPasswordConfigured: boolean
  testReady: boolean; testDelivery: 'LocalMailbox' | 'Smtp'
}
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
  const [draft, setDraft] = useState<{ email: string; username: string; password: string; clear: boolean; revision: number }>()
  const [error, setError] = useState('')
  const [status, setStatus] = useState('')
  const [busy, setBusy] = useState(false)
  const value = draft?.email ?? settings.email ?? ''
  const username = draft?.username ?? settings.smtpUsername ?? ''
  const password = draft?.password ?? ''
  const clear = draft?.clear ?? false
  const smtpChanged = username.trim() !== (settings.smtpUsername ?? '') || password !== '' || clear
  const changed = value.trim() !== (settings.email ?? '') || smtpChanged

  function edit(updates: Partial<NonNullable<typeof draft>>) {
    setDraft(current => ({ email: settings.email ?? '', username: settings.smtpUsername ?? '',
      password: '', clear: false, revision: settings.revision, ...current, ...updates }))
    setStatus('')
    setError('')
  }

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setBusy(true); setStatus(''); setError('')
    try {
      const saved = await api<OfficialEmail>(path, 'PUT', {
        email: value, expectedRevision: draft?.revision ?? settings.revision,
        ...(smtpChanged && { smtpUsername: username, smtpPassword: password || null, clearSmtpPassword: clear }),
      })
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
      const { reference, delivery } = await api<{ reference: string; delivery: OfficialEmail['testDelivery'] }>(path + '/test', 'POST')
      setStatus((delivery === 'LocalMailbox' ? 'Test written to the local mailbox.' : 'Test accepted by the mail relay.') + ' Reference ' + reference)
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }

  return <Card className="workspace-card">
    <div className="access-actions">
      <h2>eFiscal company email</h2>
      <Badge tone={settings.notificationReady ? 'success' : 'warning'}>
        {settings.notificationReady ? settings.development ? 'Notifications saved locally' : 'Notifications enabled' : 'Notifications pending'}
      </Badge>
    </div>
    <p>Connection request notifications go to this mailbox. Use it to reply to prospective clients from your email app.</p>
    <form className="workspace-form" onSubmit={event => void save(event)}>
      <Field id="official-efiscal-email" label="Official email address">
        <Input id="official-efiscal-email" type="email" value={value} maxLength={254} required disabled={busy}
          onChange={event => edit({ email: event.target.value })} />
      </Field>
      <fieldset className="form-grid onboarding-numbering" disabled={busy || !settings.smtpHost}>
        <legend>SMTP relay</legend>
        <Field id="official-smtp-host" label="Approved SMTP host"><Input id="official-smtp-host" readOnly value={settings.smtpHost ?? ''} /></Field>
        <Field id="official-smtp-port" label="STARTTLS port"><Input id="official-smtp-port" readOnly value={settings.smtpHost ? settings.smtpPort : ''} /></Field>
        <Field id="official-smtp-sender" label="Approved sender"><Input id="official-smtp-sender" readOnly value={settings.smtpSender ?? ''} /></Field>
        <Field id="official-smtp-user" label="SMTP username"><Input id="official-smtp-user" value={username} maxLength={254}
          onChange={event => edit({ username: event.target.value })} /></Field>
        <Field id="official-smtp-password" label="SMTP password"><Input id="official-smtp-password" type="password"
          autoComplete="new-password" value={password} maxLength={1024} disabled={clear}
          placeholder={settings.smtpPasswordConfigured ? 'Saved password' : 'Enter SMTP password'}
          onChange={event => edit({ password: event.target.value })} /></Field>
        {settings.smtpPasswordConfigured && <label className="master-check"><input type="checkbox" checked={clear}
          onChange={event => edit({ clear: event.target.checked, password: '' })} /> Remove saved SMTP password</label>}
      </fieldset>
      {!settings.smtpHost && <p>Configure the approved relay host, STARTTLS port, and sender on the server to enable SMTP credentials here.</p>}
      {settings.testDelivery === 'Smtp' && !settings.testReady && settings.smtpHost &&
        <p>Save the approved official email address and the SMTP username and password to enable the test.</p>}
      <div className="access-actions">
        <Button type="submit" disabled={busy || !changed}>Save email settings</Button>
        <Button type="button" variant="light" onClick={() => void sendTest()}
          disabled={busy || changed || !settings.testReady}>Send test email</Button>
      </div>
    </form>
    {status && <p role="status">{status}</p>}
    {error && <ErrorState>{error}</ErrorState>}
  </Card>
}
