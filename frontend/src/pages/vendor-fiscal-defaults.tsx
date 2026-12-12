import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { PdfSample } from '@/components/company-template-fields'
import { Badge, Button, Card, ErrorState, Field, LoadingState, Select } from '@/components/ui'
import { api, errorMessage, manilaTimestamp } from '@/lib/account-api'
import type { FiscalChoice } from '@/lib/master-data'
import './documents.css'

const path = '/vendor/fiscal-defaults'
const queryKey = ['vendor-fiscal-defaults']
const reference = 'https://bir-cdn.bir.gov.ph/BIR/pdf/RMC%20No.%2077-2024%20Annex%20A1-B6.pdf'
const groups = [
  ['VAT', 'Value-added tax', 'Clients can load these choices into their company tax groups.'],
  ['WHT', 'Withholding tax', 'Clients see these references in their withholding setup. Eligibility and rates require company review.'],
  ['Discount', 'Discounts', 'Clients can load supported presets or review source references in their company discount groups.'],
] as const

type Defaults = {
  revision: number; publishedAt: string | null; choiceIds: string[]; choices: FiscalChoice[]
  invoicePaper: 'A4' | 'Letter'; invoiceVersion: number
}

export function VendorFiscalDefaults() {
  const defaults = useQuery({ queryKey, queryFn: () => api<Defaults>(path), retry: false })
  if (defaults.isPending) return <LoadingState label="Loading fiscal defaults…" />
  if (defaults.isError) return <ErrorState>{errorMessage(defaults.error)}</ErrorState>
  return <DefaultsEditor published={defaults.data} />
}

function DefaultsEditor({ published }: { published: Defaults }) {
  const cache = useQueryClient()
  const [draft, setDraft] = useState(published)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const dirty = draft.invoicePaper !== published.invoicePaper || draft.choiceIds.length !== published.choiceIds.length ||
    draft.choiceIds.some(id => !published.choiceIds.includes(id))

  async function reload() {
    setError(''); setNotice(''); setBusy(true)
    try {
      const fresh = await api<Defaults>(path)
      cache.setQueryData(queryKey, fresh)
      setDraft(fresh)
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }

  async function publish() {
    setError(''); setNotice(''); setBusy(true)
    try {
      const saved = await api<Defaults>(path, 'PUT', { expectedRevision: draft.revision, choiceIds: draft.choiceIds, invoicePaper: draft.invoicePaper })
      cache.setQueryData(queryKey, saved)
      setDraft(saved)
      setNotice('Fiscal defaults published.')
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }

  function toggle(id: string, checked: boolean) {
    setDraft(current => ({ ...current, choiceIds: checked ? [...current.choiceIds, id] : current.choiceIds.filter(choice => choice !== id) }))
  }

  return <>
    <Card className="workspace-card vendor-fiscal-publish">
      <div><Badge tone="neutral">{published.revision ? 'Revision ' + published.revision : 'Built-in defaults'}</Badge>
        <p>{published.publishedAt ? 'Published ' + manilaTimestamp.format(new Date(published.publishedAt)) : 'The starter settings are active.'}</p></div>
      <div className="workspace-actions">
        <Button type="button" variant="light" disabled={busy} onClick={() => void reload()}>Reload published settings</Button>
        <Button type="button" disabled={!dirty || busy} onClick={() => void publish()}>Publish defaults</Button>
      </div>
      {error && <ErrorState>{error}</ErrorState>}
      {notice && <p role="status">{notice}</p>}
    </Card>
    <Card className="workspace-card vendor-invoice-default" id="invoice-template">
      <h2>Default Sales Invoice template</h2>
      <p>All companies use the shared invoice layout with their own business details and logo. Changes apply when a new invoice is committed.</p>
      <div className="vendor-invoice-options">
        <Field id="vendor-invoice-paper" label="PDF paper size">
          <Select id="vendor-invoice-paper" value={draft.invoicePaper} disabled={busy} onChange={event => {
            const invoicePaper = event.target.value === 'Letter' ? 'Letter' : 'A4'
            setDraft(current => ({ ...current, invoicePaper }))
          }}>
            <option value="A4">A4</option><option value="Letter">Letter</option>
          </Select>
        </Field>
        <p>Current template version {published.invoiceVersion} · {published.invoicePaper}</p>
      </div>
      <PdfSample key={draft.invoicePaper} title="Sales Invoice" path={path + '/invoice-preview'} payload={{ paper: draft.invoicePaper }} />
      <a className="text-link" href={reference} target="_blank" rel="noreferrer">BIR RMC 77-2024 invoice examples</a>
    </Card>
    <div className="vendor-fiscal-groups">
      {groups.map(([group, title, description]) => <Card className="workspace-card" key={group}>
        <h2>{title}</h2><p>{description}</p>
        <div className="vendor-fiscal-choices" role="group" aria-label={title}>
          {published.choices.filter(choice => choice.group === group).map(choice => <div className="vendor-fiscal-choice" key={choice.id}>
            <label><input type="checkbox" disabled={busy} checked={draft.choiceIds.includes(choice.id)}
              onChange={event => toggle(choice.id, event.target.checked)} />{choice.label}</label>
            {choice.note && <p>{choice.note}</p>}
            {choice.source && <a className="text-link" href={choice.source} target="_blank" rel="noreferrer"
              aria-label={'Official source for ' + choice.label}>Official source</a>}
          </div>)}
        </div>
      </Card>)}
    </div>
  </>
}
