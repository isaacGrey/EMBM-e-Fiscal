import { useState, type FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Badge, Button, Card, ErrorState, Field, Input, LoadingState } from '@/components/ui'
import { api, errorMessage } from '@/lib/account-api'

type OfficialEmail = {
  email: string | null; revision: number; notificationReady: boolean; development: boolean
  smtpHost: string | null; smtpPort: number; smtpSender: string | null
  smtpUsername: string | null; smtpPasswordConfigured: boolean
  testReady: boolean; testDelivery: 'LocalMailbox' | 'Smtp'
  approvedRelays: { host: string; port: number; sender: string }[]
}
type EmailDraft = {
  email: string; host: string; port: string; sender: string; username: string; password: string; clear: boolean; revision: number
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
  const [draft, setDraft] = useState<EmailDraft>()
  const [error, setError] = useState('')
  const [status, setStatus] = useState('')
  const [busy, setBusy] = useState(false)
  const original: EmailDraft = { email: settings.email ?? '', host: settings.smtpHost ?? '',
    port: settings.smtpHost ? String(settings.smtpPort) : '', sender: settings.smtpSender ?? '',
    username: settings.smtpUsername ?? '', password: '', clear: false, revision: settings.revision }
  const { email, host, port, sender, username, password, clear } = draft ?? original
  const relayChanged = host.trim().toLowerCase() !== original.host || Number(port) !== Number(original.port) ||
    sender.trim().toLowerCase() !== original.sender
  const accountChanged = relayChanged || username.trim() !== original.username
  const smtpChanged = accountChanged || password !== '' || clear
  const changed = email.trim() !== original.email || smtpChanged
  const approved = settings.approvedRelays ?? []
  const hasSavedPassword = settings.smtpPasswordConfigured && !accountChanged

  function edit(updates: Partial<EmailDraft>) {
    setDraft(current => ({ ...original, ...current, ...updates }))
    setStatus('')
    setError('')
  }

  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    setBusy(true); setStatus(''); setError('')
    try {
      const saved = await api<OfficialEmail>(path, 'PUT', {
        email, expectedRevision: draft?.revision ?? settings.revision,
        ...(smtpChanged && { smtpHost: host, smtpPort: Number(port), smtpSender: sender,
          smtpUsername: username, smtpPassword: password || null, clearSmtpPassword: clear }),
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
        <Input id="official-efiscal-email" type="email" value={email} maxLength={254} required disabled={busy}
          onChange={event => edit({ email: event.target.value })} />
      </Field>
      <fieldset className="form-grid onboarding-numbering" disabled={busy || !approved.length}>
        <legend>SMTP relay</legend>
        <Field id="official-smtp-host" label="SMTP host"><Input id="official-smtp-host" value={host} list="official-smtp-hosts"
          maxLength={253} required={smtpChanged} onChange={event => edit({ host: event.target.value, clear: false })} /></Field>
        <Field id="official-smtp-port" label="SMTP port"><Input id="official-smtp-port" type="number" min={1} max={65535}
          value={port} list="official-smtp-ports" required={smtpChanged} onChange={event => edit({ port: event.target.value, clear: false })} /></Field>
        <Field id="official-smtp-sender" label="Sender email"><Input id="official-smtp-sender" type="email" value={sender}
          list="official-smtp-senders" maxLength={254} required={smtpChanged}
          onChange={event => edit({ sender: event.target.value, clear: false })} /></Field>
        <datalist id="official-smtp-hosts">{[...new Set(approved.map(relay => relay.host))].map(value => <option key={value} value={value} />)}</datalist>
        <datalist id="official-smtp-ports">{[...new Set(approved.map(relay => relay.port))].map(value => <option key={value} value={value} />)}</datalist>
        <datalist id="official-smtp-senders">{[...new Set(approved.map(relay => relay.sender))].map(value => <option key={value} value={value} />)}</datalist>
        <Field id="official-smtp-user" label="SMTP username"><Input id="official-smtp-user" value={username} maxLength={254}
          onChange={event => edit({ username: event.target.value, clear: false })} /></Field>
        <Field id="official-smtp-password" label="SMTP password"><Input id="official-smtp-password" type="password"
          autoComplete="new-password" value={password} maxLength={1024} disabled={clear}
          placeholder={hasSavedPassword ? 'Saved password' : 'Enter SMTP password'}
          onChange={event => edit({ password: event.target.value })} /></Field>
        {hasSavedPassword && <label className="master-check"><input type="checkbox" checked={clear}
          onChange={event => edit({ clear: event.target.checked, password: '' })} /> Remove saved SMTP password</label>}
      </fieldset>
      {approved.length ? <p>Use an approved host, port, and sender. {Number(port) === 465 ? 'Port 465 uses TLS on connection.' : 'This port uses STARTTLS.'}</p>
        : <p>An approved mail relay is required to enable SMTP settings.</p>}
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
