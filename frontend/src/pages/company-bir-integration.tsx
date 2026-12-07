import { useState, type FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { Badge, Button, Card, ErrorState, Field, LoadingState, Select } from '@/components/ui'
import { api, errorMessage, manilaTimestamp } from '@/lib/account-api'

type Configuration = { activeVersion?: number; simulation: boolean; setting?: { connectorVersion?: number; updatedAt: string } }

export function CompanyBirIntegration({ base }: { base: string }) {
  const client = useQueryClient()
  const key = ['company-bir-integration', base]
  const query = useQuery({ queryKey: key, queryFn: () => api<Configuration>(base + '/settings'), retry: false })
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [saved, setSaved] = useState(false)
  async function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const version = new FormData(event.currentTarget).get('version')
    setBusy(true); setError(''); setSaved(false)
    try {
      await api(base + '/settings', 'PUT', { connectorVersion: version ? Number(version) : null })
      await Promise.all([client.invalidateQueries({ queryKey: key }), client.invalidateQueries({ queryKey: [base + '/operations'] })])
      setSaved(true)
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }
  if (query.isPending) return <LoadingState />
  if (query.isError) return <ErrorState>{errorMessage(query.error)}</ErrorState>
  const { activeVersion, simulation, setting } = query.data
  const selected = setting?.connectorVersion
  return <Card className="workspace-card">
    <h2>Company BIR integration</h2>
    <Badge tone="warning">Government transmission disabled</Badge>
    <p>Choose the reporting mode for this company file. The simulator uses fictional responses and does not connect to BIR.</p>
    {simulation && <form className="workspace-form" onSubmit={save}>
      <Field id="company-bir-mode" label="Reporting mode">
        <Select key={setting?.updatedAt} id="company-bir-mode" name="version"
          defaultValue={String((setting ? selected === activeVersion && selected : activeVersion) || '')}>
          <option value="">Preparation only</option>
          {activeVersion && <option value={activeVersion}>Development simulation · version {activeVersion}</option>}
        </Select>
      </Field>
      {selected && selected !== activeVersion && <p>The previously selected version is unavailable. Select an approved version to resume simulation.</p>}
      {setting && <p>Updated {manilaTimestamp.format(new Date(setting.updatedAt))}</p>}
      <Button type="submit" disabled={busy}>Save reporting mode</Button>
    </form>}
    {saved && <p role="status">Company reporting mode saved.</p>}{error && <ErrorState>{error}</ErrorState>}
    <div className="connect-actions">
      <Link className="text-link" to="/portal/client/taxpayer">Taxpayer registration</Link>
      <Link className="text-link" to="/portal/client/regulatory-authorizations">Authorization evidence</Link>
      <Link className="text-link" to="/portal/client/reporting">Preparation and transmission history</Link>
    </div>
  </Card>
}
