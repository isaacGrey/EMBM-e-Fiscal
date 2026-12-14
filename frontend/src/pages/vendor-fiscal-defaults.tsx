import { useState, type FormEvent } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Tabs } from 'radix-ui'
import { useLocation } from 'react-router-dom'
import { PdfSample } from '@/components/company-template-fields'
import { TemplateVariableEditor } from '@/components/template-variable-editor'
import { Badge, Button, Card, ErrorState, Field, Input, LoadingState, Select } from '@/components/ui'
import { api, errorMessage, manilaTimestamp } from '@/lib/account-api'
import type { FiscalChoice } from '@/lib/master-data'
import { invoiceLogoSize, logoUploadLimit } from '@/lib/company-logo'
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
  invoiceStyle: { font: string; fontSize: number; accentColor: string; marginMm: number; footer: string | null
    documentNote?: string | null; documentFooter?: string | null }
  invoiceFields: string[]
  customChoices: FiscalChoice[]
}

export function VendorFiscalDefaults() {
  const defaults = useQuery({ queryKey, queryFn: () => api<Defaults>(path), retry: false })
  if (defaults.isPending) return <LoadingState label="Loading fiscal defaults…" />
  if (defaults.isError) return <ErrorState>{errorMessage(defaults.error)}</ErrorState>
  return <DefaultsEditor published={defaults.data} />
}

function DefaultsEditor({ published }: { published: Defaults }) {
  const cache = useQueryClient()
  const { hash } = useLocation()
  const [draft, setDraft] = useState(published)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const dirty = draft.invoicePaper !== published.invoicePaper || draft.choiceIds.length !== published.choiceIds.length ||
    draft.choiceIds.some(id => !published.choiceIds.includes(id)) ||
    JSON.stringify(draft.invoiceStyle) !== JSON.stringify(published.invoiceStyle) ||
    JSON.stringify(draft.customChoices) !== JSON.stringify(published.customChoices)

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
      const saved = await api<Defaults>(path, 'PUT', { expectedRevision: draft.revision, choiceIds: draft.choiceIds,
        invoicePaper: draft.invoicePaper, invoiceStyle: draft.invoiceStyle, customChoices: draft.customChoices })
      cache.setQueryData(queryKey, saved)
      setDraft(saved)
      setNotice('Fiscal defaults published.')
    } catch (failure) { setError(errorMessage(failure)) }
    finally { setBusy(false) }
  }

  function toggle(id: string, checked: boolean) {
    setDraft(current => ({ ...current, choiceIds: checked ? [...current.choiceIds, id] : current.choiceIds.filter(choice => choice !== id) }))
  }
  function style<K extends keyof Defaults['invoiceStyle']>(key: K, value: Defaults['invoiceStyle'][K]) {
    setDraft(current => ({ ...current, invoiceStyle: { ...current.invoiceStyle, [key]: value } }))
  }

  function addChoice(choice: FiscalChoice) {
    if (draft.customChoices.some(item => item.id === choice.id)) return 'This classification code already exists.'
    setDraft(current => ({ ...current, customChoices: [...current.customChoices, choice], choiceIds: [...current.choiceIds, choice.id] }))
    return ''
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
    <Tabs.Root key={hash} defaultValue={hash === '#invoice-template' ? 'template' : 'VAT'}>
      <Tabs.List className="doc-entry-tablist" aria-label="Fiscal defaults">
        {groups.map(([group, title]) => <Tabs.Trigger key={group} value={group}>{title}</Tabs.Trigger>)}
        <Tabs.Trigger value="add">Add classification</Tabs.Trigger>
        <Tabs.Trigger value="template">Invoice template</Tabs.Trigger>
      </Tabs.List>
      <Tabs.Content value="template">
    <Card className="workspace-card vendor-invoice-default" id="invoice-template">
      <h2>Default Sales Invoice template</h2>
      <p>All companies use the shared invoice layout with their own business details and logo. Changes apply when a new invoice is committed.</p>
      <p>{logoUploadLimit} {invoiceLogoSize}</p>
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
      <fieldset className="form-grid onboarding-numbering" disabled={busy}><legend>Template appearance</legend>
        <Field id="invoice-style-font" label="Typeface"><Select id="invoice-style-font" value={draft.invoiceStyle.font}
          onChange={event => style('font', event.target.value)}>
          <option value="sans">Sans serif</option><option value="serif">Serif</option><option value="mono">Monospace</option>
        </Select></Field>
        <Field id="invoice-style-size" label="Text size"><Select id="invoice-style-size" value={draft.invoiceStyle.fontSize}
          onChange={event => style('fontSize', Number(event.target.value))}>
          {[9, 10, 11].map(size => <option key={size} value={size}>{size} pt</option>)}
        </Select></Field>
        <Field id="invoice-style-color" label="Accent color"><Input id="invoice-style-color" type="color" value={draft.invoiceStyle.accentColor}
          onChange={event => style('accentColor', event.target.value)} /></Field>
        <Field id="invoice-style-margin" label="Page margins"><Select id="invoice-style-margin" value={draft.invoiceStyle.marginMm}
          onChange={event => style('marginMm', Number(event.target.value))}>
          {[12, 15, 18, 21, 24].map(size => <option key={size} value={size}>{size} mm</option>)}
        </Select></Field>
        <Field id="invoice-style-footer" label="Print footer"><Input id="invoice-style-footer" maxLength={500} value={draft.invoiceStyle.footer ?? ''}
          onChange={event => style('footer', event.target.value || null)} /></Field>
      </fieldset>
      <fieldset className="workspace-form" disabled={busy}><legend>Invoice notes and document fields</legend>
        <p>The invoice keeps the seller, buyer, item table, and tax and amount breakdown in fixed positions.</p>
        <TemplateVariableEditor variables={published.invoiceFields} fields={[
          { id: 'vendor-invoice-note', label: 'Note above items', value: draft.invoiceStyle.documentNote ?? '', rows: 2, limit: 240,
            change: value => style('documentNote', value || null) },
          { id: 'vendor-invoice-dynamic-footer', label: 'Additional invoice footer', value: draft.invoiceStyle.documentFooter ?? '', rows: 3, limit: 500,
            change: value => style('documentFooter', value || null) },
        ]} />
      </fieldset>
      <PdfSample key={draft.invoicePaper + JSON.stringify(draft.invoiceStyle)} title="Sales Invoice" path={path + '/invoice-preview'}
        payload={{ paper: draft.invoicePaper, style: draft.invoiceStyle }} />
      <a className="text-link" href={reference} target="_blank" rel="noreferrer">BIR RMC 77-2024 invoice examples</a>
    </Card>
      </Tabs.Content>
      {groups.map(([group, title, description]) => <Tabs.Content key={group} value={group}>
        <Card className="workspace-card">
        <h2>{title}</h2><p>{description}</p>
        <div className="vendor-fiscal-choices" role="group" aria-label={title}>
          {[...published.choices.filter(choice => !choice.id.startsWith('custom-')), ...draft.customChoices]
            .filter(choice => choice.group === group).map(choice => <div className="vendor-fiscal-choice" key={choice.id}>
            <label><input type="checkbox" disabled={busy} checked={draft.choiceIds.includes(choice.id)}
              onChange={event => toggle(choice.id, event.target.checked)} />{choice.label}{choice.rate != null ? ' · ' + choice.rate + '%' : ''}</label>
            {choice.note && <p>{choice.note}</p>}
            {choice.source && <a className="text-link" href={choice.source} target="_blank" rel="noreferrer"
              aria-label={'Official source for ' + choice.label}>Official source</a>}
          </div>)}
        </div>
        </Card>
      </Tabs.Content>)}
      <Tabs.Content value="add" forceMount className="vendor-fiscal-add">
        <AddClassification add={addChoice} disabled={busy || draft.customChoices.length >= 60} />
      </Tabs.Content>
    </Tabs.Root>
  </>
}

const classifications = {
  VAT: [['VATable', 'VATable'], ['VATExempt', 'VAT-exempt'], ['ZeroRated', 'Zero-rated'], ['NonVAT', 'Non-VAT'], ['Other', 'Other tax classification']],
  WHT: [['CreditableWithholding', 'Creditable withholding'], ['WithholdingVAT', 'Withholding VAT']],
  Discount: [['Commercial', 'Commercial'], ['OtherStatutory', 'Statutory reference']],
}
const treatments = {
  VAT: [['Exclusive', 'VAT-exclusive'], ['Inclusive', 'VAT-inclusive']],
  WHT: [['NetSales', 'Net sales'], ['GrossTotal', 'Gross total']],
  Discount: [['Line', 'Item line'], ['Document', 'Entire document']],
}

function AddClassification({ add, disabled }: { add: (choice: FiscalChoice) => string; disabled: boolean }) {
  const [group, setGroup] = useState<FiscalChoice['group']>('VAT')
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    const form = new FormData(event.currentTarget)
    const label = String(form.get('label')).trim()
    const failure = add({ id: 'custom-' + String(form.get('code')).trim().toLowerCase(), group, label,
      rate: Number(form.get('rate')), classification: String(form.get('classification')), treatment: String(form.get('treatment')),
      note: String(form.get('note')).trim() || null, source: null })
    setError(failure)
    setNotice(failure ? '' : label + ' added to the draft. Publish defaults to share it with clients.')
    if (!failure) event.currentTarget.reset()
  }
  return <Card className="workspace-card"><h2>Add a fiscal classification</h2>
    <form onSubmit={submit}><fieldset className="form-grid onboarding-numbering" disabled={disabled}>
      <Field id="new-fiscal-group" label="Fiscal group"><Select id="new-fiscal-group" value={group}
        onChange={event => setGroup(event.target.value as FiscalChoice['group'])}>
        {groups.map(([value, label]) => <option value={value} key={value}>{label}</option>)}
      </Select></Field>
      <Field id="new-fiscal-code" label="Classification code"><Input id="new-fiscal-code" name="code" pattern="[A-Za-z0-9][A-Za-z0-9\-]{0,23}" required /></Field>
      <Field id="new-fiscal-label" label="Classification name"><Input id="new-fiscal-label" name="label" maxLength={100} required /></Field>
      <Field id="new-fiscal-kind" label="Classification type"><Select key={group} id="new-fiscal-kind" name="classification">
        {classifications[group].map(([value, label]) => <option value={value} key={value}>{label}</option>)}
      </Select></Field>
      <Field id="new-fiscal-rate" label="Rate (%)"><Input id="new-fiscal-rate" name="rate" type="number" min="0" max="100" step="0.0001" required /></Field>
      <Field id="new-fiscal-treatment" label="Treatment"><Select key={group} id="new-fiscal-treatment" name="treatment">
        {treatments[group].map(([value, label]) => <option value={value} key={value}>{label}</option>)}
      </Select></Field>
      <Field id="new-fiscal-note" label="Applicability note"><Input id="new-fiscal-note" name="note" maxLength={240} /></Field>
      <div><Button type="submit">Add classification</Button></div>
    </fieldset></form>
    {error && <ErrorState>{error}</ErrorState>}
    {notice && <p role="status">{notice}</p>}
  </Card>
}
